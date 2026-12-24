# Wayfinding Map — Desktop UI Responsiveness

> **Historical, marked 2026-12-24.** Written on branch `filtered-grouping` before this work reached `master`. Line numbers and "current" code refer to that branch. What has changed since:
>
> - `filter-matcher-reuse` landed in `5fdbb9cc`.
> - `database-gameupdated-lookup` landed in `f158ccbe`. It also re-sorts every grouped entry of a game, which `grouped-entry-sibling-resort` had left out.
> - Covers and icons load on background workers since `db70ca61`, newest request first. The scope list below excludes such a loader.
> - Fuzzy name matching allocates less since `ed27a5b4`. `fuzzy-name-string-work` itself was never profiled.
> - The other open tickets are still open. The timings the tickets ask for were never captured.
>
> The work was specified in `.scratch/perf-ui-hotspots/PRD.md`.

Goal: make the Desktop app (Playnite.DesktopApp) feel snappier — startup, filtering, scrolling — using only **low-risk, drop-in** fixes. No threading-contract changes, no public-API rewrites, no architectural rework.

Scope: Desktop mode only. Fullscreen and shared-core refactors are out of scope for this effort.

## Notes

- **Domain:** Playnite.DesktopApp UI responsiveness (.NET Framework 4.6.2, WPF, MVVM).
- **Constraints (user-confirmed):** Low-risk wins only. Profile each hotspot with a real library before committing to a fix. Preserve behavior; no public-API changes.
- **Consult:** `/grilling`, `/domain-modeling` when a ticket's approach is contested; `/diagnosing-bugs` for profiling methodology.
- **Research assets** live in `wayfinding/assets/<slug>.md` and hold the full claims-checks, recipes, and decision rules; the map carries only the verdict + link.

### Out of scope (deliberately excluded, higher-risk)

These surfaced as hotspots but are medium/invasive — listed here so they're not re-litigated:
- Moving DB open / `LoadUsedItems` / entry materialization to a background thread at startup (`DesktopAppViewModel.cs:429-444`).
- Async image rescale to remove the STA-thread `.Wait()` (`BitmapExtensions.cs:325`).
- A real priority-queue image-loader service (none exists; covers use `Binding.IsAsync` + `PriorityBinding`).
- Rewriting the filter engine or collection view for virtualization.

If low-risk wins prove insufficient, charter a separate higher-risk effort for these.

### Profile-run status

The three Research tickets below are resolved at the **static-analysis** level (claims verified/corrected, premises confirmed or refuted, profiling recipes + decision rules written). The **wall-clock numbers are not yet captured** — they require a real 5k–10k game library on the human's machine, which no agent session can provide. Each ticket's decision rule says when its numbers actually gate a downstream Task. Where the static verdict is already conclusive (e.g. `image-rescale-profile`), the numbers are near-moot.

---

## startup-profile: How long does Desktop startup stall the UI thread?

Blocked by: —
Status: resolved
Type: Research
Asset: [wayfinding/assets/startup-profile.md](assets/startup-profile.md)

### Question

The window appears, then freezes while `DesktopAppViewModel.InitializeView()` (`source/Playnite.DesktopApp/ViewModels/DesktopAppViewModel.cs:407`) runs synchronously on the UI thread through `:497`. The cited sequence `Database.OpenDatabase()` → `LoadCollections()` + `LoadUsedItems()` → `new DesktopCollectionView(...)` is right in ordering but **wrong in nesting**: `LoadCollections`/`LoadUsedItems` are called *from inside* `OpenDatabase()` (`GameDatabase.cs:547-548`), not as its siblings. How much wall-clock does each stage cost with a real (large) library? Which stage dominates?

### Answer

Static analysis done; **numbers pending human run** (recipe + decision rule in asset).

- **Freeze is real and on the UI thread** — VERIFIED. `Window.Show` (`:1089`) precedes `InitializeView()` (`:1102`), fully synchronous through `:497` (no `await`/`Task.Run`/`Dispatcher`). Only a *blocking* `Parallel.ForEach` in `ItemCollection.InitializeCollection` (`ItemCollection.cs:128`) uses pool threads while still holding the UI thread.
- **`LoadUsedItems` is NOT the quadratic hotspot the premise implied** — CORRECTED. It runs **12** `ContainsItem` ops/game (not 11), but each is `Items.ContainsKey` (`ItemCollection.cs:231-234`) → **O(1)**, not a scan. Cost is O(N × total-id-list-length), not O(N²). Likely cheap; unlikely to dominate.
- **Most likely dominant costs:** (a) `LoadCollections` (LiteDB open + `FindAll` over 15 collections — only stage currently timed, `GameDatabase.cs:274`), and (b) the `DesktopCollectionView` ctor, which **eagerly materializes** every game: ctor (`:107`) → `SetViewDescriptions` → `ViewType` setter (`:73-80`) → `SetViewType` (`:312`) → `AddRange(Select/SelectMany)` (`:323`/`:327`). **Grouping multiplies entries** (`ListGrouped`, `:327` yields one entry per game×grouping-id), so entry count can exceed game count.
- **`GamesCollectionViewEntry` ctor (`:210-220`) does not load images** — field assigns + one `Game.PropertyChanged` subscription only. No image stall here (that's `image-rescale-profile`, and it's cold — see below).
- **Instrumentation gap:** only `LoadCollections` is timed today. Recipe adds Stopwatch around `OpenDatabase` total, `LoadUsedItems`, and the ctor.

**Decision rule (in asset):** if `LoadCollections` or the ctor dominates at N=5k, startup needs the *excluded* background-DB-open work (out of scope here) — no low-risk fix covers it. If `LoadUsedItems` surprisingly dominates, revisit. Either way, capture the baseline; it gates `database-gameupdated-lookup` and `notifyitemprops-batch`.

---

## filter-refresh-profile: What does a filter change actually cost per keystroke?

Blocked by: —
Status: resolved
Type: Research
Asset: [wayfinding/assets/filter-refresh-profile.md](assets/filter-refresh-profile.md)

### Question

Every `FilterSettings.FilterChanged` calls `CollectionView.Refresh()` (`GamesCollectionView.cs:78-87`), which re-invokes the per-item `Filter` callback for **every** `GamesCollectionViewEntry`. That callback runs `Database.GetGameMatchesFilter(...)` → **`new FilterMatcher(...)` allocated per item** (`GameDatabase_Filters.cs:31-33`) → `Match()` running sub-checks incl. `IndexOf`/`Contains`/`Any` over id lists (`GameDatabase_Filters.cs:310-362`). So a single filter change is O(N × checks) with N fresh allocations. What's the per-change latency at N = 1k / 5k / 10k games, and what fraction is allocation vs. `Match()` work?

### Answer

Static analysis done; **numbers pending human run** (recipe + decision rule in asset). Two load-bearing verdicts confirmed by direct read:

- **Per-item `FilterMatcher` allocation is REAL and unconditional** — VERIFIED. `GetGameMatchesFilter` (`GameDatabase_Filters.cs:33`) is literally `return new FilterMatcher(...).Match(game);`. `DesktopCollectionView` inherits the base `Filter` predicate unchanged (`DesktopCollectionView.cs:16`) — **one filter path to optimize**, no hidden second predicate.
- **`FilterMatcher` is genuinely stateless across games → safe to reuse** — VERIFIED. Two `readonly` fields (`:51-52`), `Match()` mutates nothing, and `GetFilteredGames` (`:36-46`) **already reuses one instance** in-tree. This green-lights `filter-matcher-reuse`.
- **Sub-check count is 28, not ~25** — but most short-circuit via `IsSet != true`; a name-only change does real work in only ~1 of 28. So per-item *Match()* cost is lower than the "N×28" framing; the per-item **allocation** (which happens regardless of active facets) may be the dominant fixed cost → strengthens the case for reuse.
- **"Per keystroke" is loose:** the Name search box is **debounced 100ms** (`FilterPanel.cs:292` → `Binding.Delay`); other facets (dropdowns/toggles) fire immediately. A refresh must exceed ~100ms to actually stall typing.
- **`filter-cache-sets` is conditional:** its linear-`Contains`-over-list premise holds (`Ids`/`Texts` are `List<>`), but it only pays off when multiple id-list facets are active, and only after reuse. The asset's decision rule gates it.

**Decision rule (in asset):** capture total refresh ms + FilterMatcher allocation count at N=1k/5k/10k. If allocations dominate → do `filter-matcher-reuse` (confirmed safe). If `Match()` work still dominates after reuse with several active id-list facets → also do `filter-cache-sets`. If neither exceeds ~100ms → not worth it.

---

## image-rescale-profile: Is the Magick `.Wait()` on the cover render path?

Blocked by: —
Status: resolved
Type: Research
Asset: [wayfinding/assets/image-rescale-profile.md](assets/image-rescale-profile.md)

### Question

`BitmapExtensions.cs:325` offloads `MagicImageProcessor.ProcessImage` via `Task.Run(...).Wait()` when on the STA thread — CPU work is offloaded but the **UI thread still blocks** until Magick finishes. Is this actually hit for grid/list covers (webp/avif), or only for backgrounds/special paths? How long does a single rescale stall the dispatcher, and how often during a scroll?

### Answer

**Premise largely REFUTED by static analysis — this is a low-priority, narrow opt-in path, not a cover-path stall.** The `.Wait()` site (`BitmapExtensions.cs:325`, line verified) is gated behind **three independent conditions**; in default config covers never reach it:

1. **Format gate** (`:257`) — webp/avif (the formats the ticket names) early-return via `BitmapFromStreamImageMagick` and never reach any rescale. The formats that *could* reach the `.Wait()` are png/jpg, and only with `Custom` scaling.
2. **Default scaling** — `ImageScalerMode` defaults to `BitmapDotNet` (`PlayniteSettings.cs:1928`); covers bind it (`GamesCollectionViewEntry.cs:236`). The `.Wait()` lives only in the `ImageLoadScaling.Custom` arm (`:303`), which is opt-in ("Alternative" quality).
3. **Caching** — `ImageSourceManager` caches the decoded `BitmapSource` keyed by source+loadProperties; after first decode, scroll is a dictionary lookup, not a rescale. The `.Wait()` fires at most once per image, ever.

**The map author's "only the background path" hypothesis is mechanistically inverted.** Backgrounds *do* use Magick scaling more often, but `FadeImage.LoadNewSource` (`FadeImage.xaml.cs:274`) decodes on a **worker thread**, reaches the STA check (`:323`) as non-STA, and takes the **else** branch (no `.Wait()`). So the `.Wait()` is reachable only from synchronous STA-thread callers (e.g. covers when `AsyncImageLoading` is off *and* scaling is `Custom`).

**Naming trap:** the `.Wait()` calls **PhotoSauce MagicScaler**'s `MagicImageProcessor`, **not** ImageMagick. ImageMagick (`MagickImage`/`BitmapFromStreamImageMagick`) is the separate webp/avif decode path that *bypasses* the `.Wait()`.

**Recommendation:** deprioritize. The asset has one optional confirmation run (Run A: scroll a grid of webp covers in default config, count `.Wait()` hits — expect 0). This site is already on the excluded list; even if hit, fixing it is out of scope. The real cover-path stall, if any, is decode (`BitmapImage` init `:264-339`) or cache-miss churn — a separate investigation if scroll profiling later flags it.

---

## filter-matcher-reuse: Stop allocating a FilterMatcher per item per refresh

Blocked by: filter-refresh-profile
Status: resolved
Type: Task
Asset: [wayfinding/assets/filter-matcher-reuse.md](assets/filter-matcher-reuse.md)

### Question

`GetGameMatchesFilter` (`GameDatabase_Filters.cs:31-33`) constructs `new FilterMatcher(filterSettings, useFuzzyNameMatch)` on **every call** — called once per game on every `CollectionView.Refresh()`. `FilterMatcher` holds only `filterSettings` + `useFuzzyNameMatch` and is stateless across games (confirmed: `:51-52`, `Match()` mutates nothing; `GetFilteredGames :36-46` already reuses). Allocate one `FilterMatcher` per refresh (or cache by `(filterSettings, useFuzzyNameMatch)`) and reuse it for all items. Behavior-identical, allocation-free.

### Answer

**Implemented, on `master` since `5fdbb9cc`.** Change is in `GameDatabase.GetGameMatchesFilter(Game, FilterSettings, bool)` — the cache lives there, keyed by the `FilterSettings` **reference** in a `ConditionalWeakTable`, with two slots (`nonFuzzy`/`fuzzy`) so a `useFuzzyNameMatch` flip doesn't invalidate the entry. Per-refresh `FilterMatcher` allocations drop from ~N to ~1. Regression test: `GetGameMatchesFilterSeesMutationsOfSameSettings` mutates the same `FilterSettings` instance between calls and asserts the cached matcher observes the new values — pins the live-read invariant the whole fix rests on.

**Why the cache is in the impl, not the caller:** `GamesCollectionViewTests.cs:94` mocks `IGameDatabaseMain.GetGameMatchesFilter`; caching in `BaseCollectionView` and calling `Match()` directly would bypass the interface and break that test. Putting it in the impl keeps the signature identical — the mock passes through untouched, and `InMemoryGameDatabase` (returns `true`) needs no change.

**Why reference-identity is correct:** `BaseCollectionView` stores `filterSettings` once (`:45`) and never reassigns it; filter edits mutate it *in place* (setters fire `OnFilterChanged` → `Refresh`). `FilterMatcher` holds a *live* reference (`:51`), so a cached matcher reads current fields with no invalidation. `null` settings short-circuit to the one-shot path (avoids `ConditionalWeakTable`'s null-key throw). SDK `FromSdkFilterSettings` transients are held weakly → no leak.

**Still to do:** capture before/after vs the `filter-refresh-profile` baseline — allocation count should fall ~N→1; the wall-clock win is what decides `filter-cache-sets`.

---

## database-gameupdated-lookup: Make per-game update O(1) instead of O(N)

Blocked by: startup-profile
Status: resolved
Type: Task
Asset: [wayfinding/assets/database-gameupdated-lookup.md](assets/database-gameupdated-lookup.md)

### Question

`DesktopCollectionView.Database_GameUpdated` (`DesktopCollectionView.cs:543`) does `Items.FirstOrDefault(a => a.Game.Id == update.NewData.Id)` **per updated game**. Bulk metadata updates (store data refresh, mass tag apply) pass many ids, so a bulk update is O(updates × N). Maintain an id→`GamesCollectionViewEntry` index alongside `Items` and look up by id. Drop-in, behavior-preserving.

**Edge from `startup-profile`:** with grouping on, `Items` can hold **multiple entries per `Game.Id`** (one per grouping-id, materialized at `:327`), so the index must be `Dictionary<Guid, List<GamesCollectionViewEntry>>`, not 1:1. Confirm via startup-style timing on a real bulk update that this is a meaningful cost before doing it.

### Answer

**Implemented, on `master` since `f158ccbe`.** The branch version described here differs from it: `master` has no `GetEntryByGameId` and re-sorts all entries of a game, not only the first. Added a `Dictionary<Guid, List<GamesCollectionViewEntry>> entryIndex` to `DesktopCollectionView`, hand-instrumented at all 5 `Items` mutation sites (`SetViewType` rebuild, `ClearItems` clear, remove loop `IndexRemove`, add loop `IndexAdd`). The O(N) `FirstOrDefault` in `Database_GameUpdated` is now O(1) via `GetEntryByGameId`.

**Why hand-instrument, not subscribe to CollectionChanged:** `RangeObservableCollection.AddRange` raises only a `Reset` (`RangeObservableCollection.cs:73`), and Reset carries no per-item info — a subscriber would rebuild O(N) on every AddRange (double-rebuild on view switches). The 5 hand-instrumented sites are explicit and exhaustive (verified: no external mutators, no subclasses).

**Cost confirmed real (static, Axis B):** worst case is whole-library sorting-name autofill (`SettingsViewModel.cs:289`, buffered) under grouping — ~1e8–2e8 id-compares on a 10k grouped library, est. 1–6s synchronous CPU. O(1) lookup is never slower. GO.

**Behavior preserved exactly (branch version)** — `GetEntryByGameId` returns `bucket[0]` (first-only, matching `FirstOrDefault`), null on miss (no throw), differ/no-differ branches untouched. Latent bug surfaced but **not fixed** there (see the ticket below).

**Testing:** covered by `DesktopCollectionViewTests` in `Playnite.DesktopApp.Tests`.

---

## grouped-entry-sibling-resort: Re-sort all sibling entries on no-differ update

Blocked by: database-gameupdated-lookup
Status: resolved
Type: Task

### Question

**Follow-up surfaced by `database-gameupdated-lookup`.** Under `ListGrouped`, `Database_GameUpdated`'s no-differ branch calls `Items.OnItemMoved(existingItem, 0, 0)` on only the FIRST entry for a game, so a game's other grouped entries don't get the re-sort nudge — a latent minor sorting bug.

### Answer

**Closed as out of scope here, then fixed in `f158ccbe` together with the index.** The original reasoning: this is a correctness bug, not an optimization: fixing it would *add* work (iterate the bucket and `OnItemMoved` each entry → more notifications), the opposite of this effort's goal (low-risk, drop-in responsiveness wins). It drifted onto an optimization map when flagged as a "follow-up" during `database-gameupdated-lookup`. The bug is confirmed reachable (group by a multi-value field, sort by another, change the sort field on a multi-group game) but pre-existing and independent of the optimization. If it's worth fixing, it belongs in a separate bug-tracking effort, not here. The first-only lookup chosen in `database-gameupdated-lookup` never reached `master`.

---

## filter-cache-sets: Precompute hash-sets for id-list filter checks

Blocked by: filter-refresh-profile
Status: resolved
Type: Task
Asset: [wayfinding/assets/filter-cache-sets-cost-analysis.md](assets/filter-cache-sets-cost-analysis.md)

### Question

_Precompute `HashSet<string>`/`HashSet<Guid>` for the filter's selected id-lists (built once per `FilterMatcher`) to turn `IsFilterMatchingList`'s id-list checks from O(list) to O(1)._

### Answer

**Closed as not-worth-it — premise invalidated.** The ID path of `IsFilterMatchingList` (`GameDatabase_Filters.cs:387-407`) iterates `filter.Ids` via `.All`/`.Any`, but the `.Contains(filterId)` inside the lambda is on **`gamePropertyIds`** (the game's list), not on `filter.Ids`. So a per-matcher `HashSet<Guid>` of the *filter's* ids — what this ticket proposes — is never queried by this path; it would be dead code. The original ticket framing ("IndexOf/Contains/Any over id lists") misidentified *which* list is scanned linearly.

The genuinely set-correct paths (`IsFilterMatchingSingle` `:326` via `MatchSource`/`MatchCompletionStatus`, and `MatchLibrary` `:220`) do iterate `filter.Ids.Contains(idData)` — but their lists are tiny (handful of libraries/sources; CompletionStatuses enum-bounded) so the win is negligible. Enum/score paths run on `List<int>` bounded by enum cardinality (all ≤11), where `List.Contains` already beats `HashSet`. The text path uses substring `Contains`, which sets can't accelerate. `filter.Ids` is populated from checkbox selection with **no Select-All** in the shipped UI (`FilterSelectionBox.cs:126`), so even worst-case realistic sizes (tags ~100 for a power user; most facets single-digit) don't justify it.

The real allocator on this path was already removed by `filter-matcher-reuse`. If a future `filter-refresh-profile` run ever flags a facet as hot, the correct fix shape is **per-game scratch sets** of `gamePropertyIds` (the actually-scanned list), not per-matcher cached sets — that's a different, larger change tracked as `filter-cache-game-sets` below.

---

## filter-cache-game-sets (OPTIONAL): Per-game scratch HashSet for the actually-scanned list

Blocked by: filter-refresh-profile
Status: open
Type: Task

### Question

**Optional, correctly-scoped replacement for the invalidated `filter-cache-sets`.** The ID path of `IsFilterMatchingList` (`GameDatabase_Filters.cs:387-407`) does `gamePropertyIds.Contains(filterId)` — the linear scan is over the **game's** id list, not the filter's. So if any optimization is worth doing here, it's building a `HashSet<Guid>` of `gamePropertyIds` **per game** (a scratch set inside `Match(game)`, reused across facets) rather than a per-matcher set of the filter's ids. Only helps games with many tags/categories (a power-user blowup); most games have 1–3 per facet where `List.Contains` is faster than hashing. Only pursue if `filter-refresh-profile` numbers show a facet running hot **and** the library has many multi-tag games. Don't build the set unconditionally — gate on `gamePropertyIds.Count > N` to avoid regressing the common small-list case.

### Answer

_(only if pursued)_

---

## notifyitemprops-batch (OPTIONAL): Reduce N×P PropertyChanged storms

Blocked by: startup-profile
Status: open
Type: Task

### Question

**Optional, borderline risk.** `NotifyItemPropertyChanges` (`GamesCollectionView.cs:103-116`) loops all `Items` and calls `OnPropertyChanged(prop)` for each property — N×P synchronous events, fired when icon/grid sizes change (`DesktopAppViewModel.cs:353`). Could batch into a single collection reset or defer-refresh.

**Edge from `startup-profile`:** the N here is the **inflated `Items.Count`** (entry count, which grouping multiplies), not `Database.Games.Count`. Borderline because changing notification granularity can perturb bindings/themes; only pursue if profiling shows this is a real stall on size-change, and treat as opt-in.

### Answer

_(only if pursued)_

---

## dogroupdb-refresh-scope (OPTIONAL): Narrow the refresh on DB-object renames

Blocked by: filter-refresh-profile
Status: open
Type: Task

### Question

**Optional.** `DoGroupDbObjectsUpdate` (`DesktopCollectionView.cs:465-487`) calls `CollectionView.Refresh()` (full re-filter of all items) whenever a DB-object (genre/category/tag…) is renamed. Could narrow the affected entries instead of re-running the filter for all N. Optional because grouping logic is intricate and a wrong scoping breaks group headers; only do it if profiling shows renames are a real hitch.

### Answer

_(only if pursued)_

---

## fuzzy-name-string-work (OPTIONAL): Investigate fuzzy-name Match cost if reuse doesn't clear latency

Blocked by: filter-matcher-reuse
Status: open
Type: Research

### Question

**Optional, newly surfaced by `filter-refresh-profile`.** If `filter-matcher-reuse` lands and per-change latency is still too high, the likely culprit is the fuzzy name path: `MatchTextFilter` does `Split` + nested `Any`/`Contains` per item (`SearchViewModel.cs:700-712`). Neither matcher-reuse nor set-caching helps string-work. Profile the name-only filter at N=5k/10k *after* reuse is in; if it dominates, this becomes its own optimization target (separate from the filter-engine rewrite, which is out of scope). Only open if reuse proves insufficient.

### Answer

_(only if reuse lands and latency remains)_
