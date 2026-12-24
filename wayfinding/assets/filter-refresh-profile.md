# filter-refresh-profile research summary

> **Historical, marked 2026-12-24.** Written on branch `filtered-grouping` before this work reached `master`. Line numbers and "current" code refer to that branch. The reuse landed. The later [cost analysis](filter-cache-sets-cost-analysis.md) rejected `filter-cache-sets`, which this file calls warranted. See [ui-responsiveness.md](../ui-responsiveness.md) for what landed.

Research ticket for `ui-responsiveness.md` → `filter-refresh-profile`.
Investigates the per-keystroke cost of a filter change and gates two Task tickets
(`filter-matcher-reuse`, `filter-cache-sets`) plus the related `dogroupdb-refresh-scope`.

Branch audited: `filtered-grouping`. All file:line refs below are real and current.

---

## Claims checked

| # | Claim (from the ticket / map) | Verdict | Evidence (file:line) |
|---|---|---|---|
| 1 | `FilterSettings.FilterChanged` → `CollectionView.Refresh()` | **VERIFIED** | `GamesCollectionView.cs:78-87` — `FilterSettings_FilterChanged` calls `CollectionView.Refresh()`; handler wired in ctor at `:48`. |
| 2 | Refresh re-invokes the per-item `Filter` predicate for every `GamesCollectionViewEntry` | **VERIFIED** | `GamesCollectionView.cs:50` (`CollectionView.Filter = Filter;`) and `:67-76` (the `Filter(object item)` predicate calls `Database.GetGameMatchesFilter(...)`). WPF `ListCollectionView.Refresh()` runs the `Filter` predicate over all items. |
| 3 | `GetGameMatchesFilter(...)` allocates `new FilterMatcher(...)` on **every call** (per item per refresh) | **VERIFIED (KEY)** | `GameDatabase_Filters.cs:31-34` — body is literally `return new FilterMatcher(filterSettings, useFuzzyNameMatch).Match(game);`. No caching, no field. Called once per item by the predicate. |
| 4 | `Match()` runs ~25 sub-checks | **PARTIALLY VERIFIED** | `Match()` at `GameDatabase_Filters.cs:60-147` makes **28** `if (!MatchXxx) return false;` calls (lines `:62`-`:144`). Off-by-a-few; the real count is 28. |
| 5 | Sub-checks include `IndexOf`/`Contains`/`Any` over id lists (`GameDatabase_Filters.cs:310-362`) | **VERIFIED** | `IsFilterMatchingList` at `:310-362` does `Contains`/`Any`/`All` over `List<Guid>` ids (`:348`, `:353`, `:357`) and `Contains`/`Any`/`All` over object names (`:326`, `:331`, `:335`). Used by 10 of the 28 checks. |
| 6 | A single filter keystroke is O(N × checks) with N fresh allocations | **PARTIALLY VERIFIED (important nuance)** | Structure is correct, BUT (a) most sub-checks short-circuit via `IsSet != true` when their filter facet is inactive, so for a **name-only** keystroke only `MatchName` does real work while the other 27 fast-return; (b) the Name search box is **debounced 100ms** (`FilterPanel.cs:292`, `delay: 100` → `Binding.Delay`, see `BindingTools.cs:77-79`), so it is not strictly "per keystroke" — it fires once ~100ms after typing pauses. One `FilterMatcher` allocation still happens per item regardless of which facets are active. |
| 7 | `FilterMatcher` is stateless across games (safe to reuse one instance per refresh) | **VERIFIED (KEY)** | `GameDatabase_Filters.cs:49-58` — the class holds exactly two `readonly` fields: `filterSettings` and `useFuzzyNameMatch`. `Match(Game)` reads `game` only as a parameter; no field is mutated in `Match()` or any `MatchXxx` helper. `GetFilteredGames` at `:36-46` already reuses one instance across all games — existing proof-by-example that reuse is behavior-identical. |
| 8 | Refresh runs synchronously on the UI thread with no debouncing/throttling between keystrokes and the refresh | **PARTIALLY VERIFIED** | The refresh itself (`CollectionView.Refresh()` at `:86`) is synchronous on whatever thread `FilterChanged` fires on — the UI thread, since the binding pushes the property change there. There is no in-handler debounce/throttle. The only buffering is the 100ms `Binding.Delay` on the Name search box binding (`FilterPanel.cs:292`). Other filter facets (dropdowns) have no debounce at all and fire `OnFilterChanged` immediately on property set (`FilterSettings.cs:975-993`). |
| 9 | `DesktopCollectionView` overrides the per-item Filter predicate or re-wires FilterChanged | **REFUTED (no such override)** | `DesktopCollectionView.cs:16` — `class DesktopCollectionView : BaseCollectionView`; grep finds no `CollectionView.Filter =` and no `FilterChanged +=` in this file. It inherits the base predicate (`GamesCollectionView.cs:50`/`:67-76`) and the base `FilterChanged`→`Refresh` wiring (`:48`/`:78-87`). (Two OTHER `FilterChanged` subscribers exist in Desktop for UI work only — clearing the active preset `DesktopAppViewModel.cs:263/270-276` and scrolling to top `LibraryGridView.cs:54/78-87` — neither affects the filter cost.) |

### The two key verdicts

- **(a) Is `FilterMatcher` really allocated per-item-per-refresh?** — **YES, VERIFIED.** `GameDatabase_Filters.cs:31-34` is unconditional: `return new FilterMatcher(...).Match(game);`. With N items in the view, one refresh = N allocations of `FilterMatcher` (plus the object header / finalizer-bookkeeping overhead each).
- **(b) Is `FilterMatcher` genuinely stateless across games?** — **YES, VERIFIED.** Only two `readonly` fields, both inputs; `Match()` is a pure read of `game` + `filterSettings`. `GetFilteredGames` (`:36-46`) already relies on this. **`filter-matcher-reuse` is safe by construction.**

---

## FilterMatcher anatomy

Source: `GameDatabase_Filters.cs:49-371`.

**Fields (the entire state):**
- `private readonly FilterSettings filterSettings;` (`:51`)
- `private readonly bool useFuzzyNameMatch;` (`:52`)

That is all. No mutable fields, no caches, no per-call scratch buffers held on `this`.

**Constructor cost** (`:54-58`): two reference/value assignments. Effectively free. **The cost being optimized away by reuse is NOT the ctor body — it is the GC allocation of the object itself (header + 2 fields + allocator work) happening N times per refresh.**

**Stateless across games?** Yes (see verdict 7). `Match(Game)` takes `game` as a parameter and every `MatchXxx` helper reads `game.*` / `filterSettings.*` only. No helper writes an instance field. Reusing one instance for all N games in a single refresh pass is behavior-identical — the existing `GetFilteredGames` already does exactly this (`:36-46`).

**Caveats for the reuse ticket (not blockers, just confirm at implementation):**
- `FilterMatcher` is `internal`; reuse stays inside `GameDatabase`. The public `GetGameMatchesFilter(Game, FilterSettings, bool)` API is unchanged.
- Reuse must key on `(filterSettings, useFuzzyNameMatch)`. Within one `CollectionView.Refresh()` pass both are constant (captured by the `Filter` closure at `GamesCollectionView.cs:74`), so a single `FilterMatcher` per refresh is correct. Do NOT cache across refreshes by identity unless you also account for `filterSettings` being mutated in place (the same `FilterSettings` object is mutated as the user edits filters) — simplest correct approach is **one fresh `FilterMatcher` per refresh**, reused across all items in that refresh.

---

## Match() sub-check breakdown

`Match()` (`GameDatabase_Filters.cs:60-147`) makes **28** sub-check calls. Each is an `if (!MatchXxx(game)) return false;`. Categorized by cost shape:

| Category | Count | Methods (line) | Cost per call (when facet ACTIVE) | Cost when facet INACTIVE |
|---|---|---|---|---|
| Trivial flag/bool compare | 3 | `MatchInstallStatus` `:149`, `MatchFavorite` `:163`, `MatchHidden` `:165` | O(1), no alloc | O(1) |
| Enum-segment lookup (`MatchEnumField`/`IsScoreFilterMatching`: `Contains` over `Values` list) | 10 | `MatchPlaytime` `:213`, `MatchInstallSize` `:215`, `MatchLastActivity` `:227`, `MatchRecentActivity` `:229`, `MatchDateAdded` `:231`, `MatchDateModified` `:233`, `MatchUserScore` `:235`, `MatchCommunityScore` `:237`, `MatchCriticScore` `:239`, `MatchReleaseYear` `:200` | O(values) linear `Contains` on `List<>` | early-return (`IsSet != true`) |
| Free-text string match (`IndexOf` or fuzzy) | 2 | `MatchName` `:175`, `MatchVersion` `:217` | `IndexOf`/`Contains` (cheap); fuzzy path → `SearchViewModel.MatchTextFilter` does `.Split()` (alloc) + nested `Any`/`Contains` (allocs) — **the expensive path** | early-return (null/empty) |
| Single id/text match (`IsFilterMatchingSingle` `:278`) | 2 | `MatchCompletionStatus` `:225`, `MatchSource` `:245` | `Contains(Guid)` or `ContainsPartOfString` (string) | early-return (`!IsSet`) |
| Library id `Contains` | 1 | `MatchLibrary` `:167` | `Contains(Guid)` on `Ids` list | early-return (`IsSet != true`) |
| Multi-value list match (`IsFilterMatchingList` `:310`) | 10 | `MatchSeries` `:241`, `MatchRegions` `:243`, `MatchAgeRatings` `:247`, `MatchGenres` `:249`, `MatchPlatforms` `:251`, `MatchPublishers` `:253`, `MatchDevelopers` `:255`, `MatchCategories` `:257`, `MatchTags` `:259`, `MatchFeatures` `:261` | `Any`/`All` + `Contains` over `List<Guid>` ids **and/or** `Contains` over object names; closure delegates + (text branch) per-name `Contains` | early-return (`!IsSet`) |
| **Total** | **28** | | | |

**Internal allocations `Match()` makes per call (beyond the `FilterMatcher` itself):**
- `IsFilterMatchingList` (`:310-362`) declares two local functions (`gameHasItemWithStringMatch` `:324`, `gameHasItemWithIdMatch` `:341`). When passed to `Any`/`All` (`:331`,`:335`,`:353`,`:357`) each yields a **delegate allocation** (the local-func reference boxed into a predicate) because they capture `gamePropertyObjects`/`gamePropertyIds`/`filterSettings`. So each *active* list-check costs ≥1 delegate alloc.
- `MatchName` fuzzy path (`:197` → `SearchViewModel.MatchTextFilter` `:668-715`) does `filter.Split(...)` and `toMatch.Split(...)` (`:700-701`) → **two `string[]` allocations** plus the per-word `Any`/`ContainsInvariantCulture` closure (`:705-707` → another delegate alloc).
- `MatchName` `Substring(1)` at `:194` and `:194` → one string alloc on the non-fuzzy path when the leading `!`/`^` prefix is stripped.

**Key behavior nuance (gates the profiling interpretation):** for the common keystroke case — typing in the **Name** filter box — only `MatchName` is active; the other 27 sub-checks hit their `IsSet != true`/empty fast-return. So per-item `Match()` cost for a name-only keystroke ≈ (one `FilterMatcher` alloc) + (one `IndexOf` or one fuzzy `Split`+scan). The other ~25 checks only light up when the user has facets selected in the filter panel. **Profiling must therefore run TWO scenarios:** (1) name-only, (2) name + several id-list facets selected (worst case).

---

## What can be settled from code alone

1. **`filter-matcher-reuse` is safe and correct.** `FilterMatcher` is stateless across games (verdict 7/b). Reusing one instance per refresh is behavior-identical — proven by the existing `GetFilteredGames` (`:36-46`) which already does it. No further validation needed beyond a before/after profiling diff.

2. **The "per-item allocation" claim is real.** `GameDatabase_Filters.cs:31-34` unconditionally `new`s a `FilterMatcher` per `GetGameMatchesFilter` call, and `CollectionView.Refresh()` calls the `Filter` predicate (which calls `GetGameMatchesFilter`) once per item (`GamesCollectionView.cs:67-76`). So **N allocations per refresh is guaranteed**, independent of which facets are active.

3. **The "O(N × checks)" framing is structurally right but the constant is usually small.** 28 checks exist, but only the *active* facets do work; inactive facets early-return. For a name-only keystroke, ~1 of 28 checks does real work. The expensive path is the **fuzzy** name match (`useFuzzyNameMatch == true`, i.e. `settings.FuzzyMatchingInNameFilter`), which allocates per item via `Split`.

4. **The "per keystroke" framing is imprecise.** The Name filter is debounced 100ms via `Binding.Delay` (`FilterPanel.cs:292`). So it's "per typing-pause", not literally per key. Other facets (dropdowns/toggles) fire immediately with no debounce (`FilterSettings.cs:975-993`). This changes the UX bar: a 100ms-stale refresh is less harmful than a per-key stall of the same duration, but a refresh that itself takes >100ms defeats the debounce and blocks typing.

5. **`filter-cache-sets` is structurally warranted but only for the multi-facet case.** `IsFilterMatchingList` does linear `Contains`/`Any` over `List<Guid>` (`Ids` is `List<Guid>`, `FilterSettings.cs:206`) and `List<string>` (`Texts`, `:189`). Precomputing `HashSet<Guid>`/`HashSet<string>` once per `FilterMatcher` (i.e. in its ctor, synergizing with reuse) turns those O(list) lookups into O(1). But this only matters when those facets are actually selected — for name-only filtering it adds nothing.

6. **NOT settleable from code (needs the human's profile):** the actual ms numbers at N=1k/5k/10k, and the alloc-vs-Match split. The decision rule below uses placeholders the human fills in.

---

## Profiling recipe

Goal: produce the baseline numbers that `filter-matcher-reuse` and `filter-cache-sets` will be measured against, and split allocation cost from `Match()` work.

### Setup
- Build: `Release` x64, Desktop app (`Playnite.DesktopApp`). Debug builds skew allocation/GC heavily.
- Libraries: profile at **N = 1k, 5k, 10k** games. If you can't get 10k, 1k + 5k is acceptable; 10k is where the win matters most.
- Two scenarios per N:
  - **A. Name-only filter** (type into the Name search box). Exercises only `MatchName`; isolates allocation cost + the cheap/expensive name path.
  - **B. Name + 3–4 id-list facets** selected in the filter panel (e.g. Genre + Platform + Tag + Feature), `UseAndFilteringStyle` on. Worst case: exercises `IsFilterMatchingList` ×10 with active `Any`/`All`.
- For each scenario, also note whether **`FuzzyMatchingInNameFilter`** is on or off (it switches `MatchName` between `IndexOf` and `MatchTextFilter`/`Split`).

### Instrumentation 1 — total refresh wall-clock (do this first, it's the headline number)
Wrap `FilterSettings_FilterChanged` in `source/Playnite/GamesCollectionView.cs:78-87`. Use `System.Diagnostics.Stopwatch`:

```csharp
private void FilterSettings_FilterChanged(object sender, FilterChangedEventArgs e)
{
    if (IgnoreViewConfigChanges) return;
    var sw = System.Diagnostics.Stopwatch.StartNew();
    Logger.Debug("Refreshing collection view filter.");
    CollectionView.Refresh();
    sw.Stop();
    Logger.Info($"### PROFILE CollectionView.Refresh: {sw.Elapsed.TotalMilliseconds} ms (N={Items.Count})");
}
```
Log total ms + `Items.Count` per refresh. Run scenario A and B at each N; type a few queries (clear → 3-char → 6-char). Record the median refresh time.

### Instrumentation 2 — FilterMatcher allocation count per refresh (proves the N-allocations claim)
Add a temp static counter to the `FilterMatcher` ctor in `source/Playnite/Database/GameDatabase_Filters.cs:54-58`:

```csharp
internal static int _allocCount;
public FilterMatcher(FilterSettings filterSettings, bool useFuzzyNameMatch)
{
    this.filterSettings = filterSettings;
    this.useFuzzyNameMatch = useFuzzyNameMatch;
    System.Threading.Interlocked.Increment(ref _allocCount);
}
```
Read & reset around the refresh: in the same `FilterSettings_FilterChanged` instrumentation, capture `_allocCount` before and after `CollectionView.Refresh()` and log the delta. Expect delta ≈ `Items.Count` (confirms verdict 3). This is the number `filter-matcher-reuse` drives to 1.

### Instrumentation 3 — per-item Match() sample, to split alloc vs Match cost (do this last, only if needed)
To separate "cost of allocating FilterMatcher" from "cost of running Match()", time `Match()` alone on a representative sample and compare to the per-item average from Instrumentation 1:

```csharp
// In GetGameMatchesFilter at GameDatabase_Filters.cs:31-34, temporarily:
var fm = new FilterMatcher(filterSettings, useFuzzyNameMatch);   // alloc cost isolated here
var sw = Stopwatch.StartNew();
var result = fm.Match(game);
sw.Stop();
// log sw.ElapsedTicks accumulated over the refresh pass
```
Better: capture total `Match()` ticks across the whole refresh pass (sum) vs total refresh ms. The difference ≈ allocation + predicate dispatch + `CollectionView` overhead.

If you have a memory profiler (dotMemory / PerfView), a single snapshot-diff of `FilterMatcher` instance count before/after one refresh is the cleanest allocation proof and supersedes Instrumentation 2.

### What to record (fill into the map's Answer block)
For each (N, scenario A/B, fuzzy on/off):
- total `CollectionView.Refresh` ms (median of ~5 runs)
- `FilterMatcher` allocations per refresh (== N expected)
- per-item `Match()` ms (mean) from Instrumentation 3
- alloc fraction ≈ (per-item avg − per-item Match ms) / per-item avg

---

## Decision rule

Let **T(N)** = median `CollectionView.Refresh` ms at library size N (scenario B, the worst case), and **alloc-fraction** = share of per-item time attributable to `new FilterMatcher` (from the split).

- **If `T(5000) > 150 ms` (scenario B) OR `T(5000) > 100 ms` (scenario A):**
  → **do `filter-matcher-reuse`.** It is zero-risk (verdict 7/b), drops N allocations/refresh to 1, and removes the alloc-fraction entirely. This alone should bring the number down meaningfully because the ctor is called N times.
  - Rationale for the threshold: the Name filter is debounced 100ms; a refresh taking longer than that blocks the next keystroke and defeats the debounce. 100–150 ms is also the lower bound of "perceptible lag" for typing.
- **After `filter-matcher-reuse`, re-profile. If `T(5000)` is STILL > 150 ms (scenario B) AND the remaining cost is dominated by `Match()` (alloc-fraction now ~0):**
  → **also do `filter-cache-sets`.** This is the case where the linear `Contains`/`Any` over `List<Guid>` id-lists is the bottleneck. Precompute `HashSet<Guid>`/`HashSet<string>` in the (now single, reused) `FilterMatcher` ctor.
- **If `T(5000) < 60 ms` in scenario A and `< 100 ms` in scenario B, before any change:**
  → **not worth it.** The debounce already masks it and the user does not perceive a stall. Close the Task tickets as wontfix-with-data.
- **Edge: if `T` is dominated by the FUZZY name path** (fuzzy on, `MatchTextFilter` doing `Split` + nested `Any`/`Contains` per item):
  → flag this separately. `filter-cache-sets` does not help here; the cost is string work in `MatchName`, not id-list lookups. Out of scope for these two tickets — note it for a future `match-name-fuzzy` ticket if it shows up.
- **If the profile shows `T` is dominated by something OTHER than `Filter`/`Match`** (e.g. `CollectionView` sort/group re-evaluation, container recycling):
  → neither Task ticket will help; report and re-scope. The refresh also re-runs Sort/GroupDescriptions, which `filter-matcher-reuse`/`filter-cache-sets` do not touch.

Use the lower of (A, B) to decide whether to bother at all; use B to decide whether `filter-cache-sets` is needed on top of reuse.

---

## Implications for downstream tickets

- **`filter-matcher-reuse` — CONFIRMED SAFE, proceed.** `FilterMatcher` is stateless across games (only 2 readonly input fields; `Match()` mutates nothing — verdict 7). `GetFilteredGames` already reuses one instance (`GameDatabase_Filters.cs:36-46`), so the pattern is proven in-tree. Recommended implementation: allocate one `FilterMatcher` per `CollectionView.Refresh()` pass (keyed on the constant `(filterSettings, useFuzzyNameMatch)` for that pass) and have the per-item predicate call `matcher.Match(game)` instead of going through `GetGameMatchesFilter`. Keep the public `GetGameMatchesFilter` API as-is for SDK callers (it can keep allocating per call — correctness over micro-opt at the public boundary). No behavior change.

- **`filter-cache-sets` — WARRANTED, but CONDITIONAL on profile.** The linear-`Contains`-over-`List<Guid>`/`List<string>` pattern is real (`IsFilterMatchingList :339-358`, `Ids`/`Texts` are `List<>` per `FilterSettings.cs:189/206`). Precomputing `HashSet`s in the reused `FilterMatcher` ctor turns those O(list) checks O(1). But it only pays off when those facets are *selected* (scenario B); for name-only filtering it's dead code. Synergizes cleanly with reuse (build sets once in the single ctor). Only pursue if Instrumentation 1 shows scenario-B `T(5000)` stays high after reuse.

- **`dogroupdb-refresh-scope` (related) — supported.** It calls the same `CollectionView.Refresh()` (`DesktopCollectionView.cs:465-487` per the map), so it pays the same N×28 + N-allocations cost on every DB-object rename. The baseline numbers from this ticket directly justify scoping that down; `filter-matcher-reuse` would also make the full-refresh fallback cheaper if the narrow-scope fix proves too risky.

- **New finding the map should reflect (map corrections):**
  - The Name filter path is **debounced 100ms** (`FilterPanel.cs:292`), not strictly per-keystroke. The map's question wording ("per keystroke") should note this — it raises the bar for what counts as a problem (a refresh must exceed the debounce to stall typing).
  - The sub-check count is **28**, not ~25.
  - For the common name-only case, only `MatchName` is active; the other 27 short-circuit. So the realistic per-item cost is lower than "N × 28 checks" suggests — the allocation (which happens regardless) may be the dominant fixed cost at low active-facet counts.
  - `DesktopCollectionView` does **not** override the Filter predicate (verdict 9) — there is a single filter path to optimize, no second hidden predicate to chase.
