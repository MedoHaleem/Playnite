# Filtered Grouping Verification Shape

> **Historical, marked 2026-12-24.** Written before the feature was built. It landed in `5519eba4`, with a simpler design: the checkbox is always enabled, and there is no `ExactIds`, `GetExactSelectedIds` or `CanShowSelectedGroupsOnly`. When the option doesn't apply to the current grouping, it has no effect. The tests on `master` are `SelectedGroupFilterTests`, `DesktopCollectionViewTests` and `FilterSettingsTests`.

## Test seams

- Add `SelectedGroupFilterTests.cs` to `source/Tests/Playnite.DesktopApp.Tests`. Test the pure `SelectedGroupFilter` interface through real `FilterSettings` and `GamesCollectionViewEntry` values. Build a projected entry with `GamesCollectionViewEntry.GetAdvancedGroupedEntry` and `InMemoryGameDatabase`; use the normal entry constructor for the `None` fallback. Do not instantiate `DesktopCollectionView` for the mapping matrix.
- Extend `source/Tests/Playnite.Tests/Settings/FilterSettingsTests.cs` for `IdItemFilterItemProperties.ExactIds`, `ShowSelectedGroupsOnly`, SDK conversion, clearing, change events, `IsActive`, and JSON compatibility.
- Add a narrow `BaseCollectionView` test in `source/Tests/Playnite.Tests` using a small test subclass and a mocked `IGameDatabaseMain`. Invoke the collection view predicate directly to prove it is `game match && IsEntryVisible(entry)`, without constructing a WPF control or the Desktop database-event graph.
- Keep `DesktopAppViewModel` and `FilterPanel` binding checks as manual smoke coverage. Their constructors/templates require substantially more application state than the behavior under test.

## Automated matrix

### SelectedGroupFilter

- For Category, Genre, Developer, Publisher, Tag, Feature, Platform, Series, Age Rating, and Region, assert exact selected-ID hit is visible and an unselected projected ID is hidden.
- Use multiple selected IDs to prove membership is set-based rather than first-item-only.
- Select `Guid.Empty` and assert a `*.Empty` projected entry is visible; omit it and assert the same entry is hidden.
- Assert fail-open visibility for no filter, an empty ID list, a text-only filter, text plus IDs, a filter on a different field, and every unsupported `GroupableField`.
- Assert the collection predicate still hides a group entry when its underlying game fails the ordinary game filter, even if its projected group ID is selected.
- Assert the selected-only gate is off when the preference is false and delegates to the helper when it is true; this can use the test collection subclass rather than WPF.

### FilterSettings and presets

- Default `ShowSelectedGroupsOnly` to false and prove it alone does not make `IsActive` true.
- Assert setting the flag raises `PropertyChanged` and `FilterChanged` with `ShowSelectedGroupsOnly`, so collection refresh is triggered.
- Assert `ClearFilters` resets the flag and includes it in the batched change notification; verify other filters are cleared as before.
- Assert `AsPresetSettings`, `FromSdkFilterSettings`, and `ApplyFilter` round-trip both true and false values.
- Assert live `FilterSettings` JSON and SDK `FilterPresetSettings` JSON preserve true, while JSON omitting the new property deserializes to false.
- Assert `ExactIds` returns the existing non-empty `Ids` list only when `Text` is empty, returns null for text or no IDs, preserves `Guid.Empty`, and raises its derived-property notification from both setters.
- Exercise `FilterPreset.CopyDiffTo` with differing nested settings to confirm the existing whole-settings replacement carries the flag.

## Manual smoke matrix

- In Desktop grouped view, select exact values matching the grouping field, enable the checkbox, and verify unselected groups disappear while matching games remain governed by the normal filter. Verify group counts reflect visible projected entries.
- Verify `None` appears only when `Guid.Empty` is selected, and a game with several values can appear only under selected values.
- Verify the checkbox remains visible but disabled for text-only, mismatched, unsupported, or empty selections; a checked dormant preference remains checked and becomes effective when applicability returns.
- Toggle grouping, filter fields, and OR/AND mode; verify normal game matching is unchanged and the collection refreshes without rebuilding the visible semantics incorrectly.
- Clear filters, save a preset, apply it again, and verify the flag and selected values restore together. Verify the preset's optional view-options choice does not control this filter flag.
- Verify the same persisted setting is inert in Fullscreen mode and that old configuration/preset JSON loads with the false default.

The automated seams prove the domain rule and persistence contract without WPF. Manual checks are limited to binding/template presence, actual WPF grouping/count projection, and end-to-end preset behavior.
