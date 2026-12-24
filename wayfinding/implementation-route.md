# Filtered Grouping Implementation Route

> **Historical, marked 2026-12-24.** Written before the feature was built. It landed in `5519eba4`, with a simpler design: the checkbox is always enabled, and there is no `ExactIds`, `GetExactSelectedIds` or `CanShowSelectedGroupsOnly`. When the option doesn't apply to the current grouping, it has no effect. `GamesCollectionViewTests.cs` was not added either. The build steps were corrected for the current projects.

Issue #4304 is best implemented as a small Desktop projection filter layered
after the existing game matcher. Do not restrict the fan-out that creates
`GamesCollectionViewEntry` objects: the same fan-out exists in both the initial
view build and incremental game-add path, and projection-time filtering would
make those paths diverge.

## Ordered changes

1. **Add the persisted contract.**
   - In `source/PlayniteSDK/Models/FilterPreset.cs`, add
     `FilterPresetSettings.ShowSelectedGroupsOnly` as a non-nullable `bool`
     with the normal `false` default.
   - In `source/Playnite/Settings/FilterSettings.cs`, add
     `IdItemFilterItemProperties.ExactIds` as `[JsonIgnore]`. Return the
     existing non-empty `Ids` list by reference only when `Text` is empty;
     otherwise return `null`. Raise `ExactIds` notifications from both the
     `Ids` and `Text` setters. Preserve `Guid.Empty` as an ordinary ID.
   - Add `FilterSettings.ShowSelectedGroupsOnly` near
     `UseAndFilteringStyle`. Its setter raises `PropertyChanged` and
     `FilterChanged`, but the flag is excluded from `IsActive` because it does
     not change game matching.
   - Reset the flag in `ClearFilters` and add it to that method's batched
     change list. Copy it in `AsPresetSettings`, restore it in
     `FromSdkFilterSettings`, and compare/apply it in `ApplyFilter`.
   - Do not add a top-level `FilterPreset` field or change
     `FilterPreset.CopyDiffTo`; replacing the nested `Settings` object already
     carries the new value.

2. **Add the Desktop-owned mapping module.**
   - Create `source/Playnite.DesktopApp/SelectedGroupFilter.cs` as a pure
     static/internal module with two methods:
     `GetExactSelectedIds(FilterSettings, GroupableField)` and
     `IsEntryVisible(FilterSettings, GroupableField, GamesCollectionViewEntry)`.
   - Map only Category, Genre, Developer, Publisher, Tag, Feature, Platform,
     Series, AgeRating, and Region. Each mapping must use the matching filter
     property and the projected singular entry object, including the `Serie`
     property spelling for Series.
   - Return `null` for no filter, empty IDs, text-only, text-plus-ID,
     mismatched, and unsupported groupings. Treat a nullable projected ID of
     `null` as unsupported/fail-open; treat `Guid.Empty` as valid and test it
     with the corresponding `*.Empty` entry object.
   - Do not add a second mutable group-ID property to
     `GamesCollectionViewEntry`; its singular projected object is already set
     by `GetAdvancedGroupedEntry`.

3. **Insert the collection seam.**
   - In `source/Playnite/GamesCollectionView.cs`, add
     `protected virtual bool IsEntryVisible(GamesCollectionViewEntry entry) => true`.
   - Keep the existing private predicate and change its result to
     `Database.GetGameMatchesFilter(...) && IsEntryVisible(entry)`.
   - In `source/Playnite.DesktopApp/DesktopCollectionView.cs`, override the
     hook. If `ShowSelectedGroupsOnly` is false, return true; otherwise defer
     to `SelectedGroupFilter.IsEntryVisible` using the current
     `ViewSettings.GroupingOrder`.
   - Leave both `SetViewType` fan-out paths unchanged. The existing
     `FilterChanged` subscription refreshes the `ListCollectionView`, so WPF
     grouping and group counts naturally reflect visible projected entries.

4. **Expose applicability to the filter panel.**
   - In `source/Playnite.DesktopApp/ViewModels/DesktopAppViewModel.cs`, add
     `CanShowSelectedGroupsOnly`, derived from
     `SelectedGroupFilter.GetExactSelectedIds(AppSettings.FilterSettings,
     AppSettings.ViewSettings.GroupingOrder) != null`.
   - Raise it from `FilterSettings_PropertyChanged` and when
     `ViewSettings_PropertyChanged` receives `GroupingOrder`. Do not coerce
     the stored flag when applicability is lost; a checked dormant preference
     must remain checked and become effective again later.

5. **Add the checkbox.**
   - In `source/Playnite.DesktopApp/Controls/Views/FilterPanel.cs`, insert the
     checkbox immediately after `UseAndFilteringStyle`.
   - Extend `SetToggleFilterWithTooltip` with an optional enabled-source/path.
     Bind `IsChecked` two-way to
     `AppSettings.FilterSettings.ShowSelectedGroupsOnly`, and bind `IsEnabled`
     one-way to `mainModel.CanShowSelectedGroupsOnly`.
   - Keep the checkbox visible while disabled and enable its tooltip while
     disabled with `ToolTipService.ShowOnDisabledProperty`. Do not bind
     `IsEnabled` to the stored flag.

6. **Add localization.**
   - Add `LOCShowSelectedGroupsOnlyTitle` with the English text
     `Show selected groups only` and a tooltip explaining that only exact
     selected values for the current grouping field are shown, while ordinary
     game filtering is unchanged. Add both keys near the existing filter
     style keys in `source/Playnite/Localization/LocSource.xaml`.
   - Regenerate `source/Playnite/Localization/LocalizationKeys.cs` by running
     `build/buildLocConstants.ps1` from `build/`; use the generated symbols
     `LOC.ShowSelectedGroupsOnlyTitle` and
     `LOC.ShowSelectedGroupsOnlyTooltip`.
   - Don't add `<Compile>` entries for new `.cs` files. The projects are
     SDK-style and include them automatically, so an explicit entry is a
     duplicate and fails the build.

7. **Add automated tests.**
   - Add `source/Tests/Playnite.DesktopApp.Tests/SelectedGroupFilterTests.cs`.
     Use real
     `FilterSettings`, `InMemoryGameDatabase`, and projected entries. Cover
     all ten mappings, multiple selected IDs, exact hit/miss, selected and
     unselected `Guid.Empty`, and every fail-open case.
   - Extend `source/Tests/Playnite.Tests/Settings/FilterSettingsTests.cs` for
     default false, `IsActive`, property/filter-change notifications, clear
     reset and batched notification, `ExactIds` null/list-identity/
     `Guid.Empty` semantics, SDK conversions, live and SDK JSON round-trips,
     omitted-property compatibility, and nested `FilterPreset.CopyDiffTo`.
   - Add a narrow `BaseCollectionView` test (prefer a new
     `source/Tests/Playnite.Tests/GamesCollectionViewTests.cs`) with a small
     subclass and mocked database. Invoke `CollectionView.Filter` to prove the
     predicate is ordinary game match AND entry visibility, including a
     non-matching game whose projected ID is selected.
   - Test the selected-only gate with the same subclass or pure helper: false
     delegates to ordinary visibility, true applies the selected-group rule.

## Compatibility and scope rules

- Existing config and preset JSON that omit the new boolean deserialize to
  `false`; no migration is needed. New live settings and SDK preset settings
  serialize the boolean normally.
- `FilterPreset.Settings.ShowSelectedGroupsOnly` is the only SDK preset shape
  change. Plugin-created old settings remain compatible through the false
  default.
- Fullscreen inherits the setting through `FilterSettings`, but no Fullscreen
  UI or collection predicate consumes it, so the setting remains inert there.
- Existing OR/AND behavior remains entirely in `FilterMatcher`. Selected-only
  grouping changes projected entry visibility, not which games match.
- A field mismatch, unsupported grouping, text search, text-plus-ID input, or
  empty ID list must fail open to ordinary grouping. Clearing filters is the
  only operation that turns the persisted preference off.

## Verification order

1. From `build/`, run `.\buildLocConstants.ps1` only after editing the source
   localization and inspect the generated-key diff. Run
   `.\VerifyLanguageFiles.ps1` to validate the XAML dictionaries.
2. Restore and build the solution:
   `MSBuild.exe source\Playnite.slnx /restore /t:Build /p:Configuration=Debug /m`.
3. Run the two NUnit assemblies with
   `source\packages\NUnit.ConsoleRunner.3.20.0\tools\nunit3-console.exe`, then target
   `Playnite.Tests.Settings.FilterSettingsTests` and
   `Playnite.DesktopApp.Tests.SelectedGroupFilterTests` separately when
   diagnosing failures.
4. Perform the WPF smoke matrix: checkbox presence and disabled tooltip;
   exact selected values, multiple values, `None`, group counts, OR/AND
   preservation, collection refresh, dormant checked state, clear, preset
   save/apply including optional view-options behavior, and Fullscreen
   inertness.

The projects are SDK-style and target .NET Framework 4.6.2. Build them with
MSBuild from Visual Studio or its Build Tools rather than only the `dotnet` CLI.
