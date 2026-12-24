# filter-matcher-reuse — implementation record

> **Historical, marked 2026-12-24.** Written on branch `filtered-grouping` before this work reached `master`. Line numbers and "current" code refer to that branch. It landed in `5fdbb9cc` and is compiled and tested. The regression test is called `GetGameMatchesFilterSeesMutationsOfSameSettings`, and `GamesCollectionViewTests` doesn't exist on `master`. See [ui-responsiveness.md](../ui-responsiveness.md) for what landed.

Status: **landed.** Of the handoff steps at the end, only the before/after
timing is still open.

## What changed

`source/Playnite/Database/GameDatabase_Filters.cs`
- `GetGameMatchesFilter(Game, FilterSettings, bool)` now resolves a cached
  `FilterMatcher` instead of `new FilterMatcher(...)` per call.
- Added a `ConditionalWeakTable<FilterSettings, FilterMatcherCache>` field on
  `GameDatabase` (weak keys → transient SDK `FilterSettings` get GC'd, no leak).
- Added a private `FilterMatcherCache` holding two `volatile` slots
  (`nonFuzzy`/`fuzzy`) so a flip of `useFuzzyNameMatch` doesn't invalidate the
  settings-level cache entry.
- `null` filterSettings short-circuits to the original one-shot path (avoids a
  `NullReferenceException` inside `ConditionalWeakTable`, which forbids null
  keys).

`source/Tests/Playnite.Tests/Database/GameLibraryFilterTests.cs`
- `GetGameMatchesFilterReusesMatcherAcrossCalls`: pins the reuse-safety
  invariant — mutate the *same* `FilterSettings` instance between two calls and
  assert the cached matcher observes the new values. This is the property most
  likely to silently break if someone later "optimizes" by snapshotting settings.

## The one design-deciding constraint

`GamesCollectionViewTests.cs:94` **mocks `IGameDatabaseMain.GetGameMatchesFilter`**
and `Filter_IsGameMatchAndEntryVisibility` (`:99`) relies on the mock's return
value flowing through `BaseCollectionView.Filter`. That test mocks the whole
`GameDatabase`.

**Implication:** the fix must live *inside* `GameDatabase.GetGameMatchesFilter`
(the impl), not in `BaseCollectionView` (the caller). Caching a `FilterMatcher`
in `BaseCollectionView` and calling `.Match()` directly would bypass the
interface and break that test. Putting the cache in the impl keeps the interface
signature identical, so the mocked test passes through untouched, and the real
`InMemoryGameDatabase` impl (which just returns `true`, `:218`) needs no change.

## Why reference-identity caching is correct here

- `BaseCollectionView` stores `filterSettings` once (`GamesCollectionView.cs:45`)
  and **never reassigns** the reference (confirmed by grep — only one assignment).
- Filter edits mutate the settings **in place**: every setter in `FilterSettings`
  fires `OnFilterChanged` (e.g. `FilterSettings.cs:387,408,…`), which the view
  handles by calling `CollectionView.Refresh()` — they never swap the instance.
- `FilterMatcher` holds a **live** reference to the settings
  (`GameDatabase_Filters.cs:51`, `readonly`), and `Match()` reads the fields at
  call time. So a cached matcher always reflects current settings with **no
  invalidation logic** needed.

Reference identity is therefore exactly the right cache key for the hot path,
and the regression test above is the proof.

## Leak guard

The SDK overloads (`GameDatabase_Filters.cs:22-25`) call
`FilterSettings.FromSdkFilterSettings(...)` → a **fresh** `FilterSettings` per
call. A strong-ref `Dictionary<FilterSettings,…>` keyed by reference would
retain one entry per SDK call forever. `ConditionalWeakTable` holds keys weakly,
so those transients are collected with their settings. (The app's own long-lived
settings instance is held alive by the view, so its cache entry lives as long as
the view does — desired.)

## Thread safety

- `ConditionalWeakTable` instance methods are documented thread-safe (since
  .NET 4.5; we're on 4.6.2).
- The cache's `GetOrCreate` uses `volatile` reads. A race between two first-time
  callers for the same slot can at worst create a redundant matcher that's
  immediately overwritten and discarded — never a torn read. In practice
  `CollectionView.Refresh()` runs on the UI thread, so this is academic.

## What this does NOT change

- Public API / interface signatures: unchanged.
- `GetFilteredGames` (the non-view path, `:36-46`): already reused one matcher;
  left as-is. Only the per-item `GetGameMatchesFilter` path was the allocator.
- Behavior: identical results — `FilterMatcher` is stateless across games
  (confirmed in `filter-refresh-profile`).

## Handoff-to-human (must do)

1. **Build.** `source/Playnite.slnx` with VS / MSBuild (done).
   Target: .NET Framework 4.6.2.
2. **Run the new + existing tests.** At minimum:
   - `Playnite.Tests` → `GameLibraryFilterTests.GetGameMatchesFilterReusesMatcherAcrossCalls`
     (new — must pass).
   - `Playnite.Tests` → `GameLibraryFilterTests` (whole fixture — no regressions).
   - `Playnite.Tests` → `GamesCollectionViewTests` (the mock-based filter tests
     — must still pass through the unchanged interface).
3. **Capture before/after** against the `filter-refresh-profile` baseline
   (`wayfinding/assets/filter-refresh-profile.md`): FilterMatcher allocation
   count per refresh should drop from ~N to ~1 (or 2 if fuzzy flips mid-session);
   total refresh ms should drop accordingly. The allocation reduction is
   guaranteed by construction; the wall-clock win is what needs measuring and
   feeds the decision on `filter-cache-sets`.
