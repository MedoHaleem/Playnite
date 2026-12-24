# image-rescale-profile research summary

> **Historical, marked 2026-12-24.** Written on branch `filtered-grouping` before this work reached `master`. Line numbers and "current" code refer to that branch. Since `db70ca61` covers and icons load on `AsyncImageLoader` worker threads instead of async bindings, and WebP and AVIF images are scaled while loading. The cache limit is 384 MB on 64-bit systems and 128 MB on 32-bit ones. See [ui-responsiveness.md](../ui-responsiveness.md) for what landed.

Ticket: `image-rescale-profile` — "Is the Magick `.Wait()` on the cover render path?"
Branch: `filtered-grouping` (line numbers verified against this branch on 2026-08-09).

Bottom line up front: **The `.Wait()` at `BitmapExtensions.cs:325` is NOT on the default cover render path.** It is gated behind two independent conditions that the default configuration does not satisfy. The map author's "only background path" hypothesis is *partially* correct in spirit (the background path is where Magick scaling most often runs) but wrong on the mechanism: the background path runs Magick on a *background thread*, so it does NOT take the `.Wait()` branch at all. The `.Wait()` branch is only reachable when (a) the caller is on the STA thread AND (b) the user has explicitly chosen `ImageLoadScaling.Custom` (a non-default quality setting). With default settings, covers use `BitmapDotNet` scaling, which never touches `MagicImageProcessor` at all.

---

## The Magick `.Wait()` site

- File: `source/Playnite/Common/Extensions/BitmapExtensions.cs`
- Method: `BitmapExtensions.BitmapFromStream(Stream stream, BitmapLoadProperties loadProperties = null)`
- `.Wait()` line: **325** (ticket-cited line number is CORRECT, no drift).
- The full STA branch (`:322`-`:326`):
  ```csharp
  // MagicImage can't run on UI thread.
  if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
  {
      Task.Run(() => MagicImageProcessor.ProcessImage(stream, tempStream, settings)).Wait();
  }
  else
  {
      MagicImageProcessor.ProcessImage(stream, tempStream, settings);
  }
  ```

**STA-branch condition (two gates, both required for `.Wait()`):**
1. **Outer gate** — `loadProperties?.Scaling == ImageLoadScaling.Custom` (`:303`). This is the only `switch` arm that calls `MagicImageProcessor`. The other two arms — `BitmapDotNet` (`:282`, default) and `None` (`:275`, which skips rescale entirely) — never touch MagicScaler.
2. **Inner gate** — `Thread.CurrentThread.GetApartmentState() == ApartmentState.STA` (`:323`). On any thread-pool/background thread, the else branch (`:329`) runs synchronously with no `.Wait()`.

The `.Wait()` is a deliberate workaround: `MagicImageProcessor.ProcessImage` cannot run on the STA thread directly, so when an STA-thread caller requests `Custom` scaling, the work is offloaded to `Task.Run` but the UI thread blocks on `.Wait()` until it finishes — offloaded compute, but a synchronous dispatcher stall.

**Important naming trap:** `MagicImageProcessor` is from the **PhotoSauce.MagicScaler** package (`using PhotoSauce.MagicScaler;` at line 1). It is unrelated to **ImageMagick** (the `using ImageMagick;` at line 18, used by `BitmapFromStreamImageMagick` at `:231`). The ticket says "Magick `.Wait()`" — the `.Wait()` is specifically MagicScaler, not ImageMagick.

---

## Call graph: cover binding → ... → Magick

### Grid cover path (Desktop, the one named in the ticket)

| Hop | Location | Notes |
|-----|----------|-------|
| 1. XAML template | `source/Playnite.DesktopApp/Themes/Desktop/Default/DerivedStyles/GridViewItemTemplate.xaml:17` | `<Image Name="PART_ImageCover" .../>` — no Source binding in XAML; wired in code-behind. |
| 2. Code-behind binding setup | `source/Playnite.DesktopApp/Controls/GameListItem.cs:109-127` | `PriorityBinding` set onto `ImageCover.SourceProperty`. Primary path: `GridViewCoverObjectCached`; fallback: `DefaultGridViewCoverObjectCached`. `IsAsync = mainModel.AppSettings.AsyncImageLoading` (default **true**, see `:116`). |
| 3. VM property | `source/Playnite/GamesCollectionViewEntry.cs:120` | `GridViewCoverObjectCached => GetImageObject(Game.CoverImage, true, GridViewCoverProperties);` |
| 4. Grid cover load props | `source/Playnite/GamesCollectionViewEntry.cs:232-236` | `GridViewCoverProperties = new BitmapLoadProperties(settings.GridItemWidth, 0, app.DpiScale, settings.ImageScalerMode);` — **Scaling = `settings.ImageScalerMode`**, which defaults to `BitmapDotNet` (`source/Playnite/Settings/PlayniteSettings.cs:1928`). |
| 5. Image manager | `source/Playnite/GamesCollectionViewEntry.cs:407-409` → `source/Playnite/ImageSourceManager.cs:160` `GetImage(source, cached=true, loadProperties)` |
| 6a. Cache hit | `ImageSourceManager.cs:172-188` | Decoded `BitmapSource` is cached by source string + `BitmapLoadProperties` equality. On hit, **returns immediately, no decode, no Magick**. |
| 6b. Cache miss → file | `ImageSourceManager.cs:246-270` (`File.Exists` branch) → `BitmapExtensions.BitmapFromFile` (`BitmapExtensions.cs:172`) → `BitmapFromStream` (`:249`) |
| 6c. Cache miss → DB | `ImageSourceManager.cs:282` → `GameDatabase.GetFileAsImage` (`GameDatabase.cs:988`) → `BitmapFromStream` (`BitmapExtensions.cs:249`, called at `GameDatabase.cs:1003`) |
| 7. Format gate | `BitmapExtensions.cs:257-258` | If `IsFormatForImageMagickDecode(stream)` (webp/avif) → returns via `BitmapFromStreamImageMagick` (`:231`). **This early-return bypasses the entire `shouldRescale` block, including the `.Wait()`.** |
| 8. Rescale branch (png/jpg only) | `BitmapExtensions.cs:280-334` | `shouldRescale` true only if image is larger than `MaxDecodePixel*` and `Scaling != None`. |
| 9. `Custom` arm | `BitmapExtensions.cs:303-333` | The ONLY arm that reaches `MagicImageProcessor`. Requires `loadProperties.Scaling == Custom`. |
| 10. `.Wait()` | `BitmapExtensions.cs:325` | Reached only if step 9 executed AND the calling thread is STA. |

### Background image path (the "FadeImage" hypothesis)

| Hop | Location | Notes |
|-----|----------|-------|
| 1. Control | `source/Playnite.DesktopApp/Controls/Views/Library.cs:24,32,88` | `FadeImage ImageBackground`, template part `PART_ImageBackground`. |
| 2. Binding setup | `Library.cs:160-181` (`SetBackgroundBinding`) | Binds `FadeImage.SourceProperty` to `SelectedGame.DisplayBackgroundImageObject`. |
| 3. VM property | `GamesCollectionViewEntry.cs:117` → `GetBackgroundImageObject(BackgroundImageProperties)` (`:500`) | Returns a `BitmapLoadProperties` (NOT a BitmapSource) whose `Source` is the image id/path and whose `Scaling` = `settings.ImageScalerMode` (`BackgroundImageProperties` built at `:243-247`). |
| 4. FadeImage async load | `source/Playnite/Controls/FadeImage.xaml.cs:259-289` (`LoadNewSource`) | **`image = await Task.Factory.StartNew(() => ImageSourceManager.GetImage(props.Source, false, props));`** — decode runs on a thread-pool thread, then marshals back to UI thread only to assign `Image.Source`. |
| 5. → GetImage | `ImageSourceManager.cs:160` → same file/db branches as grid path → `BitmapFromStream`. |
| 6. STA check at `.Wait()` site | `BitmapExtensions.cs:323` | Because step 4 ran the call on a thread-pool thread, `GetApartmentState()` is **MTA**, NOT STA. Takes the **else branch (`:329`)** — `MagicImageProcessor.ProcessImage(...)` runs synchronously on the worker thread, **no `.Wait()`**, no dispatcher stall. |

---

## Reachability verdicts

| # | Claim | Verdict | Evidence |
|---|-------|---------|----------|
| (a) | Grid/list covers hit the Magick `.Wait()` during scroll. | **REFUTED (default config) / VERIFIED only with `Custom` scaling** | Default `ImageScalerMode` is `BitmapDotNet` (`PlayniteSettings.cs:1928`), which selects the `:282` arm of `BitmapFromStream` and never calls `MagicImageProcessor`. The `.Wait()` requires the `Custom` arm (`:303`), reachable from grid covers only if the user has changed the Image Scaler Mode setting to "Alternative". Even then, webp/avif covers return early at `:257` and never reach any rescale. |
| (b) | The rescale is cached (hit once per image) vs. re-fired on every scroll-into-view. | **VERIFIED — cached** | `ImageSourceManager.GetImage` checks `Cache.TryGet(source, ...)` first (`:172`), and on miss calls `Cache.TryAdd(source, imageData, ...)` (`:208/255/292`). `cached=true` is passed for grid/list covers (`GamesCollectionViewEntry.cs:120` `GridViewCoverObjectCached` → `GetImageObject(..., cached:true, ...)`). The cache key includes the full `BitmapLoadProperties` (`:180`: `if (existingMetadata == loadProperties)`), so a cache entry survives as long as the decode size + scaling mode don't change. **Scrolling does NOT re-trigger decode/rescale** — once an image's BitmapSource is cached, subsequent scrolls into view are a dictionary lookup. Cache capacity is 100 MB (`ImageSourceManager.cs:20`); eviction is by memory pressure, not by view-recycling. |
| (c) | The `.Wait()` is only on the background/FadeImage path (map author's hypothesis). | **REFUTED — mechanism is the opposite** | The background/FadeImage path runs its decode on a worker thread (`FadeImage.xaml.cs:274` `Task.Factory.StartNew`), so it reaches `BitmapFromStream:323` as a non-STA thread and takes the **else** (no `.Wait()`) branch. The `.Wait()` branch is only reachable from **synchronous STA-thread callers**, i.e. the grid/list cover binding path (when `AsyncImageLoading` is false) or any direct UI-thread `GetImage` call. The hypothesis is right that the background path is "less bad than feared", but for the wrong reason — it's not that backgrounds avoid Magick, it's that they avoid the STA thread. |

---

## Caching behavior (does scroll re-trigger rescale?)

**No.** This is the single most important finding for the "how often does it fire during a scroll" sub-question.

- `ImageSourceManager.Cache` is a process-lifetime `MemoryCache` keyed by image source string (`ImageSourceManager.cs:20`). It stores the **fully decoded, frozen `BitmapSource`** (the post-rescale result), not the raw bytes.
- Grid covers pass `cached: true` (`GamesCollectionViewEntry.cs:120`).
- The cache validates the entry against the *exact* `BitmapLoadProperties` used to produce it (`:180` `existingMetadata == loadProperties`). As long as grid item size, DPI, and scaler mode are stable, the cached BitmapSource is reused.
- WPF's `VirtualizingStackPanel` recycles containers on scroll, but each recycled container re-binds `GridViewCoverObjectCached`, which re-enters `GetImage`, which hits the cache and returns the same frozen BitmapSource. **No Magick, no decode, no `.Wait()`** on the second and subsequent appearances.
- So the realistic cost model during a 5-second scroll is: **one decode per newly-seen image** (first time it scrolls into view), then cache lookups thereafter. Re-scrolling over already-seen covers is near-free.

Cache invalidation events that would force a re-decode: `Database_DatabaseFileChanged` removal (`:34`), explicit `Cache.Clear()` (`DesktopAppViewModel.cs:195,844`), or a settings change that alters `GridViewCoverProperties` (e.g. changing grid item width, DPI, or scaler mode — `InitItemViewProperties` at `GamesCollectionViewEntry.cs:222`).

---

## Format branching (webp/avif vs png/jpg)

`BitmapExtensions.IsFormatForImageMagickDecode` (`BitmapExtensions.cs:188-211`) sniffs the first 12 bytes:
- WEBP magic at offset 8 (`:194-198`)
- AVIF magic `ftypavif` at offset 4 (`:201-204`)
- AVIF variant `ftypmif1` at offset 4 (`:207-208`)

If matched, `BitmapFromStream` (`:257-258`) calls `BitmapFromStreamImageMagick` (`:231-245`), which:
- Uses **ImageMagick** (`new MagickImage(stream)` → `mImage.ToBitmapSource()`), NOT MagicScaler.
- Ignores `loadProperties` entirely (the comment at `:233-235` explains ImageMagick can't decode-to-target-size cheaply).
- **Returns before reaching the `shouldRescale` block** — so it never reaches `MagicImageProcessor`, never reaches the `.Wait()`.

**Consequence for the ticket's literal question** ("is this hit for grid/list covers (webp/avif)?"): **No, webp/avif covers specifically do NOT hit the `.Wait()`**, because the format-detection early-returns before any rescale logic. The `.Wait()` is only reachable for png/jpg (or other WPF-native formats) AND only when `Scaling == Custom` AND only on the STA thread. The ticket's framing ("webp/avif covers stall the dispatcher") is refuted by the format gate.

---

## What can be settled from code alone

**Static conclusion: with default settings, the `.Wait()` at `BitmapExtensions.cs:325` is NOT a cover-path stall during scroll.** Three independent reasons, any one of which is sufficient:

1. **Caching** (`ImageSourceManager.cs:172`): every cover after its first appearance is a cache hit; no decode, no rescale, no `.Wait()`. Scroll cost is dictionary lookups.
2. **Default scaling mode** (`PlayniteSettings.cs:1928`): `ImageScalerMode` defaults to `BitmapDotNet`, whose `BitmapFromStream` arm (`:282`) never calls `MagicImageProcessor`. The `.Wait()` site is only in the `Custom` arm (`:303`), which is opt-in.
3. **Format gate** (`BitmapExtensions.cs:257`): webp/avif — the formats the ticket specifically names — early-return through `BitmapFromStreamImageMagick` (`:231`) and bypass the entire rescale block. The `.Wait()` is unreachable for webp/avif regardless of scaling mode or thread.

The only configuration in which a cover could reach the `.Wait()` is: user has set Image Scaler Mode = "Alternative" (`Custom`) AND the cover is png/jpg (not webp/avif) AND `AsyncImageLoading` is false (so the binding resolves on the STA thread) AND the cover is not yet cached. That is a narrow, opt-in path — not the default cover render path the ticket fears.

The background/FadeImage path, despite using Magick scaling more routinely (backgrounds are large, often need downsampling, and `BackgroundImageProperties` carries the same `settings.ImageScalerMode`), runs its decode on a worker thread (`FadeImage.xaml.cs:274`), so it does NOT take the `.Wait()` branch — it takes the synchronous else branch on a non-STA thread.

---

## Per-hit timing recipe

Since the `.Wait()` is gated as shown above, a profiling run is only meaningful if you reproduce the narrow reachable configuration. Recipe for the human's machine:

**Instrumentation point:** wrap `BitmapExtensions.cs:325` with stopwatch logging. Concretely, change:
```csharp
Task.Run(() => MagicImageProcessor.ProcessImage(stream, tempStream, settings)).Wait();
```
to:
```csharp
var __sw = System.Diagnostics.Stopwatch.StartNew();
Task.Run(() => MagicImageProcessor.ProcessImage(stream, tempStream, settings)).Wait();
__sw.Stop();
logger.Info($"MagicImageProcessor STA .Wait() took {__sw.ElapsedMilliseconds} ms; src={loadProperties?.Source}");
```
(One-line change, easily reverted. Also consider a counter incremented here and logged on a timer.)

**Capture, two runs:**

*Run A — default settings (the realistic case):*
- Settings: Image Scaler Mode = Balanced (`BitmapDotNet`), Async Image Loading = on (default).
- Library: a real library with a mix of webp/avif and png/jpg covers (webp/avif from Steam store metadata are the ticket's named concern).
- Action: scroll the grid continuously for 5 seconds across ~200 distinct covers, then scroll back over the same covers.
- Capture: hit count at the `.Wait()` site; per-hit ms; total dispatcher stall (sum of per-hit ms). Also log the cache-hit ratio at `ImageSourceManager.GetImage:172`.
- Expected: **near-zero hits** at the `.Wait()` site (webp/avif early-return; `BitmapDotNet` arm for png/jpg; cache hits on the return scroll).

*Run B — worst case (the only config that can reach the `.Wait()`):*
- Settings: Image Scaler Mode = Alternative (`Custom`), Async Image Loading = OFF (restart required).
- Same library, same 5-second scroll over fresh (uncached) png/jpg covers. Pre-clear the cache (`DesktopAppViewModel` clears it on certain ops; or restart the app).
- Capture: same metrics.
- Expected: this is where you'd see per-hit stalls. Per-hit ms scales with source pixel count × Magick rescale cost (typically low-tens of ms for a 1080p png down to a grid tile, but measure on the target machine).

**Image-set guidance:** include a spread of source sizes (a few 4K backgrounds, many ~600×900 covers, some tiny icons) since rescale cost is pixel-count-dominated. Webp/avif vs png/jpg split is the most important variable to log per hit, because it determines whether the format gate fired.

---

## Decision rule

Given the static findings, apply this rule to the human's Run A numbers:

- **If Run A (default settings) shows zero or near-zero `.Wait()` hits during a 5-second scroll** (expected): the `.Wait()` is NOT a real cover-path hotspot. **DEPRIORITIZE.** Leave it on the excluded list. The perceived scroll sluggishness, if any, comes from elsewhere (image decode generally, layout, binding churn) — not this specific STA stall.
- **If Run A somehow shows covers hitting it (per-hit > ~15 ms, > ~10 hits per 5-second scroll):** investigate why — most likely the cache is being thrashed (check `Cache.Clear()` calls and eviction rate) or `AsyncImageLoading` got disabled. Only then **escalate** to a higher-risk effort, and even then the higher-leverage fix is caching/threading, not the `.Wait()` itself (which is on the excluded list for good reason).
- **If only Run B (Custom scaling + async off) shows hits:** that's a self-inflicted config, not a default-path bug. **DEPRIORITIZE**; optionally document the scaling-mode trade-off in user-facing settings text.
- **Background/FadeImage path:** even when Magick scaling runs there, it's on a worker thread and does not stall the dispatcher via `.Wait()`. **DEPRIORITIZE** the `.Wait()` for backgrounds; if background decode latency is a problem it's a separate ticket about `FadeImage`'s single-image-at-a-time `Task.Factory.StartNew`, not about `BitmapExtensions:325`.

---

## Priority recommendation

**LOWER priority than the name suggests.** The ticket's name ("image-rescale-profile" / "is the Magick `.Wait()` on the cover render path?") implies a likely-hot cover-path stall. Static analysis refutes that on three independent grounds (caching, default scaling mode, format gate). The `.Wait()` is real but narrow: opt-in `Custom` scaling + STA-thread sync binding + png/jpg + uncached, which is not the default cover render path and is specifically *not* reachable for the webp/avif covers named in the ticket.

The map author's hypothesis ("only the background path via FadeImage") is closer to the truth than the ticket's framing, but for a different reason than suspected: backgrounds do use Magick scaling more often, but they run it on a worker thread, so they avoid the `.Wait()` entirely. If a UI-thread image stall exists in the default cover path, it's at the *decode* step (BitmapImage init at `BitmapExtensions.cs:264-339`) or in cache-miss churn — not at the `.Wait()` site. Recommend the human run the timing recipe's Run A to confirm the static conclusion empirically, then close this ticket and redirect attention to other hotspots in the map.
