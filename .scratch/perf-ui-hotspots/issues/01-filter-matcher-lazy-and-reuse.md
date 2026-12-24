# Filter matching: lazy related-object lists + matcher reuse

Status: done
Spec: `../PRD.md` (see "FilterMatcher / GameDatabase filter API section")
Blocked by: none

## What to build

Implement the "FilterMatcher / GameDatabase filter API section" decisions of the spec exactly. Behavior-preserving.

## Test seam

Seam 1 (GameLibraryFilterTests)

## Acceptance criteria

Pinning tests for ID facets, text facets, AND/OR, None selections and completion-status max-GUID pass before and after; reuse test (mutate same FilterSettings between calls) passes; GetFilteredGames/GetGameMatchesFilter signatures unchanged.
- Solution builds (command in spec Testing Decisions); relevant NUnit fixtures pass.

## Comments
- Updated `FilterMatcher.IsFilterMatchingSingle` and `FilterMatcher.IsFilterMatchingList` in `source/Playnite/Database/GameDatabase_Filters.cs` to accept `Game` + selector delegates (`Func<Game, DatabaseObject>` and `Func<Game, IReadOnlyCollection<DatabaseObject>>`) and resolve related objects lazily only when `filter.Text` is non-empty.
- Updated `GameDatabase.GetGameMatchesFilter(Game, FilterSettings, bool)` to reuse cached `FilterMatcher` instances per `FilterSettings` reference via `ConditionalWeakTable<FilterSettings, FilterMatcherCache>` (two volatile slots for fuzzy/non-fuzzy, falling back to uncached for `null` settings).
- Extended `GameLibraryFilterTests` (`source/Tests/Playnite.Tests/Database/GameLibraryFilterTests.cs`) with pinning tests for single/list ID facets, `"None"` (`Guid.Empty`) selection, partial-name text facets, AND/OR combinations, legacy completion-status `Constants.MaxGuidVal`, and in-place mutation reuse across `GetGameMatchesFilter` calls (with explicit `TagCinematic`/`TagSurreal` references in setup so tag tests do not depend on `ConcurrentDictionary` `Guid` bucket order).
- Built solution with MSBuild (`Debug`) and ran `GameLibraryFilterTests` (21/21 passed), `Playnite.DesktopApp.Tests` (20/20 passed), and full `Playnite.Tests` (307/310 passed; the 3 failures in `DateTimesTests.FutureDatesAreNotWeekdays` and `ProcessStarterTests.ShellExecuteTest`/`StartProcessWaitTest` are pre-existing locale/process-count environment failures on the base commit).
