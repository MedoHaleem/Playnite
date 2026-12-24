# startup-profile research summary

> **Historical, marked 2026-12-24.** Written on branch `filtered-grouping` before this work reached `master`. Line numbers and "current" code refer to that branch. `LoadUsedItems` now collects IDs into sets first (`d5f2944a`). The timings were never captured. See [ui-responsiveness.md](../ui-responsiveness.md) for what landed.

Branch: `filtered-grouping`. All line numbers below are against the current branch HEAD.
This is a **Research** ticket. No stopwatch run was possible in this environment (no
5k-10k game library, no executable). What follows verifies the code/complexity claims
that can be settled by reading, then gives a copy-pasteable profiling recipe + decision
rule for the human to run on a real large library.

## Claims checked

| # | Claim (from the map) | Verdict | Evidence |
|---|---|---|---|
| 1 | The window appears, then the UI thread freezes while `DesktopAppViewModel.InitializeView()` runs synchronously. | **VERIFIED** | `Window.Show(this)` is at `DesktopAppViewModel.cs:1089`; `InitializeView()` is called at `:1102`, i.e. AFTER the window is shown. `InitializeView()` (`:407-497`) is fully synchronous — no `await`, no `Task.Run`, no `Dispatcher.InvokeAsync` anywhere in its body. The window paints once and then stops responding until `:497` returns. |
| 2 | `InitializeView()` ordering is `OpenDatabase()` -> `LoadCollections()` + `LoadUsedItems()` -> `new DesktopCollectionView(...)`. | **PARTIALLY VERIFIED** | The end-to-end ordering is correct, but the grouping is wrong: `LoadCollections()` and `LoadUsedItems()` are NOT separate calls made by `InitializeView()`. They are called from INSIDE `GameDatabase.OpenDatabase()` at `GameDatabase.cs:547-548`. So `InitializeView()`'s `Database.OpenDatabase()` (`:432`) is one synchronous block that itself contains LoadCollections + LoadUsedItems; the next sibling step is `new DesktopCollectionView(...)` at `:444`. Corrected sequence: `OpenDatabase()` [includes LoadCollections + LoadUsedItems] -> `new DesktopCollectionView(...)`. |
| 3 | `LoadUsedItems()` is O(N x ~11) `ContainsItem` lookups. | **PARTIALLY VERIFIED / CORRECTED** | `LoadUsedItems` is at `GameDatabase.cs:310-374`. The constant factor is **12, not 11**: there are 12 distinct `ContainsItem` invocations per game (lines 316, 321, 326, 331, 336, 341, 346, 351, 356, 359, 366, 369), over Platforms, Genres, Developers, Publishers, Tags, Categories, Series, AgeRatings, Regions, Sources, Features, CompletionStatuses. BUT the complexity characterization is misleading: `ContainsItem` (`ItemCollection.cs:231-234`) is `Items.ContainsKey(id)` — an **O(1) dictionary lookup**, not a scan. The real cost is O(N x total-id-references): for the 9 multi-id fields the `Where(a => Coll.ContainsItem(a))` is a LINQ predicate evaluated once per id in each game's id-list, plus `AddMissing` (set-add) per surviving id. So total work scales with the SUM of game id-list lengths, not with `11 x N`. For a sparse library (most games have 1-3 ids per field) this is closer to O(N); for a dense one it is larger but still dictionary-bound, not linear-scan-bound. |
| 4 | `LoadCollections()` + `LoadUsedItems()` are the cited lines `GameDatabase.cs:310/547-548`. | **VERIFIED** | `LoadCollections()` body at `:272-308` (defined) and called at `:547`; `LoadUsedItems()` body at `:310-374` (defined) and called at `:548`. All four line refs are accurate. |
| 5 | `new DesktopCollectionView(...)` materializes every game into a `GamesCollectionViewEntry` eagerly at `DesktopCollectionView.cs:323/327`. | **VERIFIED** (with refinement) | The constructor (`DesktopCollectionView.cs:83-109`) calls `SetViewDescriptions()` inside `CollectionView.DeferRefresh()` at `:105-108`. `SetViewDescriptions()` (`:197+`) sets the `ViewType` property (e.g. `:212` ListGrouped, `:230` Standard), whose setter (`:73-80`) calls `SetViewType()`. `SetViewType()` (`:312-358`) does the eager materialization: `Standard` -> `Items.AddRange(Database.Games.Select(x => new GamesCollectionViewEntry(...)))` at `:323`; `ListGrouped` -> `Items.AddRange(Database.Games.SelectMany(...))` at `:327-353`, building **one entry per (game x grouping-id)**. So on this `filtered-grouping` branch, when grouping is enabled (the common case), entry count is >= game count and can be a multiple of it. The cited `:323` and `:327` are exactly the two `AddRange` projection sites. |
| 6 | The splash stays up until it all returns. | **VERIFIED** (window-vs-splash nuance) | The mechanism is: `Window.Show` (`:1089`) -> synchronous `InitializeView()` (`:1102`). The main window is visible but the UI thread is blocked for the duration of `OpenDatabase()` + ctor, so it is unresponsive (not painting, not pumping input) until `:497` returns. Whether the literal splash window is still up is orthogonal — the observable symptom (frozen/non-pumping main window during startup) is exactly as described. |
| 7 | Nothing on the startup path already runs off the UI thread. | **VERIFIED** | No `Task.Run`/`await`/`Dispatcher`/`BackgroundWorker` in `InitializeView()` (`:407-497`), in `OpenDatabase()` (`:502-...`), in `LoadUsedItems()` (`:310-374`), or in the `DesktopCollectionView` ctor (`:83-109`). The only parallelism in this region is `Parallel.ForEach` inside `ItemCollection.InitializeCollection` (`ItemCollection.cs:128-138`, MaxDegreeOfParallelism=4) — that is a **blocking** `Parallel.ForEach` run on the UI thread; it does not free the UI thread, it just uses thread-pool threads to populate the in-memory dictionary faster while the UI thread joins on it. |

## What can be settled from code alone

1. **The freeze is real and on the UI thread.** `Window.Show` (`:1089`) precedes `InitializeView()` (`:1102`); the latter is fully synchronous and owns the UI thread until `:497`. No profiling needed to confirm the symptom.

2. **`LoadCollections` already has a timer; `LoadUsedItems`, `OpenDatabase` overall, and the `DesktopCollectionView` ctor do NOT.** `GameDatabase.cs:274` wraps `LoadCollections` in `new ExecutionTimer("DatabaseLoadCollections")` which logs `"--- Timer 'DatabaseLoadCollections', <ms> ms to complete."` at Debug level on Dispose. The other three stages have zero instrumentation, so the existing log will show you exactly one of the four numbers for free — but only LoadCollections. The recipe below adds the missing three.

3. **`ContainsItem` is O(1), so `LoadUsedItems` is NOT algorithmically quadratic.** It is O(N x avg-id-list-length) dictionary lookups + O(distinct-ids) set adds. At 5k-10k games this is almost certainly cheap (sub-100ms) unless libraries have pathologically long id lists. The map's framing as "O(N x 11) lookups" overstates the threat: it is 12 O(1) ops per game, not 12 O(N) scans. **Hypothesis: `LoadUsedItems` is unlikely to be the dominant startup cost.** The profile will confirm or refute this.

4. **The dominant startup cost is far more likely to be `LoadCollections` (LiteDB file open + `FindAll()` deserialization for 15 collections, run as a blocking `Parallel.ForEach`) and/or the `DesktopCollectionView` ctor (eager N-entry, or N x groups-entry, materialization + a `Game.PropertyChanged` subscription per entry at `GamesCollectionViewEntry.cs:218`).** Both scale linearly (or super-linearly for grouped) with game count and involve real allocation/deserialization work, unlike the cheap dictionary ops in `LoadUsedItems`.

5. **Grouping inflates entry count.** On this `filtered-grouping` branch, if `ViewSettings.GroupingOrder` is one of Category/Genre/Developer/Publisher/Tag/Feature/Platform/Series/AgeRating/Region (`DesktopCollectionView.cs:202-212`), the ctor takes the `ListGrouped` path (`:327-353`) and produces one `GamesCollectionViewEntry` per (game x grouping-id). A library grouped by Category where games average 3 categories yields ~3x entries vs game count. This is the path most likely to dominate at scale, and the profile should test BOTH a grouped and an ungrouped (Standard) configuration.

6. **`GamesCollectionViewEntry` construction does NOT load images.** The ctor (`GamesCollectionViewEntry.cs:210-220`) only assigns fields and subscribes to `Game.PropertyChanged`. Image decode happens later via WPF binding + `BitmapLoadProperties` set up in `InitItemViewProperties` (`:222-248`, called once at `DesktopAppViewModel.cs:416`, not per entry). So the ctor cost is allocation + one delegate subscription per entry — cheap individually, meaningful at N=10k but not catastrophic. This rules out the tempting-but-wrong hypothesis that the ctor is slow because of image work; it isn't. (The image path is a separate ticket: `image-rescale-profile`.)

7. **`BindingOperations.EnableCollectionSynchronization` is set AFTER the ctor populates `Items`.** At `DesktopAppViewModel.cs:445`, immediately after `new DesktopCollectionView(...)` at `:444`. So the population inside the ctor runs with NO cross-thread sync enabled — which is fine because it is single-threaded, but it also means the population cannot be naively lifted onto a background thread without first enabling sync (relevant context for the excluded background-DB-open work, not for any low-risk fix here).

## Profiling recipe

Goal: get four wall-clock numbers (OpenDatabase, LoadUsedItems, DesktopCollectionView ctor, total InitializeView) at three library sizes, for both a grouped and an ungrouped view config. Use the **Debug** build (so the existing `DatabaseLoadCollections` timer logs) and enable Debug-level file logging (Playnite writes to its log file; confirm the logger captures Debug — `ExecutionTimer` logs at Debug per `Timer.cs:26`).

### Library sizes

- **N = 1k** (baseline, sanity check).
- **N = 5k** (realistic large library).
- **N = 10k** (stress; only if a 10k library can be produced — otherwise extrapolate from 1k/5k).

If you cannot easily produce a 5k/10k library, clone a real library's `library/` folder and duplicate game entries (each game is a JSON file under the games directory) to hit the target count. Document whatever N you actually achieve.

### Instrumentation points (minimal-edition: wrap three existing call sites)

All edits are temporary profiling-only. Do NOT commit them. Use `System.Diagnostics.Stopwatch` (already referenced — see `Timer.cs:4`).

**A. `OpenDatabase` total + `LoadUsedItems` subtotal** — `source/Playnite/Database/GameDatabase.cs`

Wrap the `LoadUsedItems();` call at `:548`:
```csharp
// :547  LoadCollections();   <-- already timed by ExecutionTimer("DatabaseLoadCollections") at :274
// :548
var swUsed = Stopwatch.StartNew();
LoadUsedItems();
swUsed.Stop();
logger.Info($"PROFILE LoadUsedItems: {swUsed.ElapsedMilliseconds} ms");
```
For the `OpenDatabase` total, wrap from the start of the method body to just after `LoadUsedItems()`:
```csharp
public void OpenDatabase()
{
    var swOpen = Stopwatch.StartNew();
    try
    {
        // ... existing body through :548 ...
        logger.Info($"PROFILE OpenDatabase(total): {swOpen.ElapsedMilliseconds} ms");
    }
    finally { swOpen.Stop(); }
}
```
(Place the `PROFILE OpenDatabase(total)` log line immediately after the `LoadUsedItems()` timing at `:548`, before the new-DB-setup block at `:551+`, so it captures open+LoadCollections+LoadUsedItems without the one-time default-seed cost that only runs for a brand-new DB.)

**B. `DesktopCollectionView` ctor** — `source/Playnite.DesktopApp/DesktopCollectionView.cs`

Wrap the `SetViewDescriptions()` call inside the ctor at `:107`:
```csharp
using (CollectionView.DeferRefresh())
{
    var swCtor = System.Diagnostics.Stopwatch.StartNew();
    SetViewDescriptions();
    swCtor.Stop();
    Playnite.SDK.LogManager.GetLogger().Info($"PROFILE DesktopCollectionView.ctor(materialize): {swCtor.ElapsedMilliseconds} ms");
};
```
Note: the existing `--- Timer 'DatabaseLoadCollections', <ms> ms` line from `ExecutionTimer` will appear in the same log; no edit needed for LoadCollections.

**C. (Optional) total `InitializeView`** — `source/Playnite.DesktopApp/ViewModels/DesktopAppViewModel.cs`

Wrap the whole body of `InitializeView()` (`:407-497`) with a stopwatch and log `PROFILE InitializeView(total)`. This is the headline number the user perceives as "startup freeze."

### What to log per stage

For each (N, grouping-config) run, capture a single line per stage:
- `PROFILE OpenDatabase(total)` ms
- `--- Timer 'DatabaseLoadCollections'` ms (already exists)
- `PROFILE LoadUsedItems` ms
- `PROFILE DesktopCollectionView.ctor(materialize)` ms
- `PROFILE InitializeView(total)` ms (if instrumented)

### Run matrix

Run each N twice (cold cache after reboot, then warm) and record both — the DB-open stage is I/O-bound and cold/warm will differ significantly. For each N, run with TWO view configs:
1. **Standard / no grouping** — `ViewSettings.GroupingOrder = GroupableField.None` (exercises `:323` single-entry-per-game path).
2. **Grouped** — `ViewSettings.GroupingOrder = GroupableField.Category` (or whichever field gives the highest fan-out in the test library; exercises the `:327-353` multi-entry path).

Record results in a small table (N, cold/warm, grouped/ungrouped, stage ms). The grouped-vs-ungrouped split at the same N isolates the ctor-materialization cost from everything else.

## Decision rule

Let the four numbers per run be: `Open` = OpenDatabase total, `Col` = LoadCollections, `Used` = LoadUsedItems, `Ctor` = DesktopCollectionView ctor materialize, `Total` = InitializeView total. Work with the N=5k warm numbers as the decision basis (the most representative). Use N=10k only to check scaling headroom.

1. **If `Ctor` >= 40% of `Total` AND `Total` >= 600 ms at N=5k** (the commonly-cited perception threshold for a "snappy" vs "sluggish" app is ~500 ms):
   - The ctor materialization is the dominant UI-thread stall. This is the strongest candidate for a low-risk, drop-in win. Pursue an in-scope mitigation: defer entry materialization (e.g. populate `Items` lazily / after first dispatcher idle tick via `Dispatcher.BeginInvoke` at priority `ApplicationIdle`) WITHOUT changing the public `DesktopCollectionView` API or the threading contract. Charter a follow-up Task ticket scoped exactly to that. Note: full background materialization is OUT OF SCOPE per the map.
2. **Else if `Col` >= 40% of `Total` AND `Total` >= 600 ms at N=5k**:
   - LiteDB open + `FindAll` deserialization across 15 collections dominates. This is largely the excluded "background DB open" work; a low-risk in-scope alternative is to confirm whether the `Parallel.ForEach` (`ItemCollection.cs:128`) is actually saturating cores or contending, and whether `Cache Size=0` (`ItemCollection.cs:121`) is hurting load time. If profiling shows the parallelism is already optimal, **this stage must wait for the excluded background-DB-open effort** — do not attempt a low-risk fix here.
3. **Else if `Used` >= 20% of `Total` at N=5k** (lower bar because code analysis says it should be cheap):
   - `LoadUsedItems` is unexpectedly expensive (likely a library with very long id lists, or `AddMissing` set-growth cost). This would REFUTE the code-only hypothesis in section 3 above. Candidate low-risk fix: build the `Used*` sets with a single pass that hoists the `Where(ContainsItem)` into a precomputed set-intersect, or skip the per-game `ContainsItem` filter entirely (id lists are authoritative; unresolved ids would just need a guarded add). Charter a Task ticket only if this branch triggers.
4. **If NO single stage exceeds 30% of `Total`, or `Total` < 400 ms at N=5k**:
   - Startup is not dominated by any one of these stages, and/or is already fast enough to feel snappy. **Startup is not worth a low-risk fix and must wait for the excluded background-DB-open work.** Close `startup-profile` with the numbers and unblock the dependent tickets (`database-gameupdated-lookup`, `notifyitemprops-batch`) to proceed on their own merits using their own profiling, not a startup-derived budget.
5. **Scaling check (N=5k -> 10k)**: if any stage grows super-linearly (>2.2x when N doubles), flag it even if the absolute number is small today — it will become the bottleneck at 20k. The grouped-ctor path (`:327-353`) is the prime suspect for super-linear growth because entry count scales with (games x ids-per-game).

Default if profile is inconclusive or cannot be run: treat as case (4) — do not pursue a startup low-risk fix; the code analysis already shows `LoadUsedItems` is cheap and the only credible low-risk target is the ctor materialization, which case (1) governs.

## Map corrections

Corrections to feed back into `wayfinding/ui-responsiveness.md` (do NOT edit the map here — another process integrates):

1. **Structural correction to the `startup-profile` Question.** The Question says `InitializeView()` runs "`Database.OpenDatabase()` -> `LoadCollections()` + `LoadUsedItems()` -> `new DesktopCollectionView(...)`", implying LoadCollections/LoadUsedItems are sibling steps called from InitializeView. They are not: they are called from INSIDE `OpenDatabase()` at `GameDatabase.cs:547-548`. Suggested rewording: "`Database.OpenDatabase()` (which internally calls `LoadCollections()` at `:547` and `LoadUsedItems()` at `:548`) -> `new DesktopCollectionView(...)`."

2. **Constant-factor correction: 12, not 11.** The Question says "O(N x 11) `ContainsItem` lookups." The actual count is **12** distinct `ContainsItem` invocations per game in `LoadUsedItems` (Platforms, Genres, Developers, Publishers, Tags, Categories, Series, AgeRatings, Regions, Sources, Features, CompletionStatuses — `GameDatabase.cs:316-369`). Change "11" to "12".

3. **Complexity-characterization correction.** The Question frames the cost as the count of lookups, but `ContainsItem` is O(1) (`Items.ContainsKey`, `ItemCollection.cs:231-234`). The honest complexity is O(N x sum-of-id-list-lengths) for the 9 multi-id fields plus O(N) for the 3 scalar fields. Suggested parenthetical: "(12 `ContainsItem` calls per game; each is an O(1) dictionary lookup, so the real cost scales with total id-list length across all games, not with N^2)".

4. **Line-number accuracy: all cited lines are correct.** `DesktopAppViewModel.cs:407` (InitializeView), `GameDatabase.cs:310` (LoadUsedItems body), `GameDatabase.cs:547-548` (the two calls inside OpenDatabase), `DesktopCollectionView.cs:323` (Standard materialization), `DesktopCollectionView.cs:327` (ListGrouped materialization) — all verified against current branch HEAD. No drift.

5. **Add the missing materialization trigger to the Question.** The Question attributes materialization to "`new DesktopCollectionView(...)`" at `:323/327`. That is the right line, but the causal chain is non-obvious: the ctor calls `SetViewDescriptions()` (`:107`) -> sets `ViewType` (`:212`/`:230`) -> setter (`:73-80`) calls `SetViewType()` (`:312`) -> which runs the `AddRange(Select/SelectMany(...))` at `:323`/`:327`. Worth noting because any fix that defers materialization must intercept at the `ViewType` setter or `SetViewType`, not at the ctor signature.

6. **Dependent-ticket edge note for `database-gameupdated-lookup`.** That ticket is "Blocked by: startup-profile" and proposes an id->entry dictionary. The grouped-ctor path (`DesktopCollectionView.cs:327-353`) can produce MULTIPLE entries for the same `Game.Id` (one per grouping id), so an id->`GamesCollectionViewEntry` dictionary would need to be `Dictionary<Guid, List<GamesCollectionViewEntry>>`, not a 1:1 map. Flag this so the implementer doesn't assume 1:1.

7. **Dependent-ticket edge note for `notifyitemprops-batch`.** "Blocked by: startup-profile." The `NotifyItemPropertyChanges` site (`GamesCollectionView.cs:103-116`, called from `DesktopAppViewModel.cs:353`) loops `Items`. With grouping, `Items.Count` can be several times `Database.Games.Count`, so the N in "N x P" is the (inflated) entry count, not the game count. The profiling budget for that ticket should use entry count, not game count.
