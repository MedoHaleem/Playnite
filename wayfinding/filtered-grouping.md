# Filtered Grouping — Issue #4304

> **Historical, marked 2026-12-24.** Written before the feature was built. It landed in `5519eba4`, with a simpler design: the checkbox is always enabled, and there is no `ExactIds`, `GetExactSelectedIds` or `CanShowSelectedGroupsOnly`. When the option doesn't apply to the current grouping, it has no effect. Line numbers are from before that commit.

Goal: add a persisted filter-panel toggle that limits a grouped Desktop view to the exact selected values of its current grouping field, without changing normal game-filter semantics.

Issue: https://github.com/JosefNemec/Playnite/issues/4304

## intended-semantics: Define Selected-Only Grouping

Blocked by:
Status: resolved
Type: Grilling

### Question

What should the option mean across fields, exact/text selections, `None`, presets, and inactive states?

### Answer

Use one global **show selected groups only** toggle for every supported multi-valued field whose active grouping and filter field match: Category, Genre, Developer, Publisher, Tag, Feature, Platform, Series, Age Rating, and Region.

The toggle changes only group-entry visibility. The existing whole-game filter remains authoritative. A matching game is rendered only under exact selected IDs for the current grouping field; if none remain, it is absent from the grouped view. An explicitly selected `Guid.Empty` includes the `None` group. Text-only field filters are not a finite selection, so the toggle is inactive unless exact IDs exist. If there are no exact IDs or the grouping field is unsupported/mismatched, ordinary grouping remains and the control is disabled.

Persist the toggle in live settings and filter presets. Clearing filters turns it off. Applying a preset restores it. Existing OR/AND filter behavior continues to decide which games match, not which selected group IDs are shown. Group counts remain counts of visible projected entries.

## current-pipeline: Locate The Change Seam

Blocked by:
Status: resolved
Type: Research

### Question

Why do unselected groups survive filtering, and where can selected-only projection be added without rebuilding grouped entries?

### Answer

Desktop multi-value grouping fans each game out into one `GamesCollectionViewEntry` per metadata ID (`source/Playnite.DesktopApp/DesktopCollectionView.cs:271-345`), including a fallback entry for `None`. The collection predicate then tests only `entry.Game` (`source/Playnite/GamesCollectionView.cs:59-67`). Thus every projected entry of a matching game survives, including entries assigned to unselected values. Incremental updates duplicate the fan-out (`source/Playnite.DesktopApp/DesktopCollectionView.cs:568-623`).

Prefer an entry-aware Desktop visibility hook in the collection predicate over projection-time restriction. It can compare the entry's singular grouped value with the exact selected IDs and needs only `CollectionView.Refresh()` when filters/toggle change; projection-time filtering would require centralizing both fan-out paths and rebuilding whenever selection changes. WPF groups and counts then naturally include only visible entries. Keep `BaseCollectionView` responsible for normal game matching and let `DesktopCollectionView` add the group-entry condition.

## filter-contract: Map Fields To Exact Selections

Blocked by: intended-semantics, current-pipeline
Status: resolved
Type: Prototype

### Question

What is the smallest coherent API that maps the current `GroupableField` to both its exact selected IDs and the projected entry's singular group ID, including `Guid.Empty`, while keeping filter-model and Desktop concerns separated?

### Answer

Keep grouping knowledge out of the filter model. Add a derived, non-serialized `IReadOnlyCollection<Guid> ExactIds` interface to `IdItemFilterItemProperties` (`source/Playnite/Settings/FilterSettings.cs:186-255`): return the existing `Ids` list only when it has items and `Text` is empty; otherwise return `null`. Notify it from both setters. This preserves `FilterMatcher`'s text-first rule (`source/Playnite/Database/GameDatabase_Filters.cs:317-359`), including malformed text-plus-ID input, without copying IDs or treating `Guid.Empty` specially.

Put the `GroupableField` translation in a pure Desktop-owned `SelectedGroupFilter` module, with only `GetExactSelectedIds(FilterSettings, GroupableField): IReadOnlyCollection<Guid>` (also reusable for applicability/enabled state) and `IsEntryVisible(FilterSettings, GroupableField, GamesCollectionViewEntry): bool` as its interface. Its private nullable `GetProjectedGroupId(...)` helper reads the entry's singular object: Category/`Category`/`Category.Id`, Genre/`Genre`/`Genre.Id`, Developer/`Developer`/`Developer.Id`, Publisher/`Publisher`/`Publisher.Id`, Tag/`Tag`/`Tag.Id`, Feature/`Feature`/`Feature.Id`, Platform/`Platform`/`Platform.Id`, Series/`Series`/`Serie.Id`, AgeRating/`AgeRating`/`AgeRating.Id`, and Region/`Region`/`Region.Id` (group/filter/entry). All other groupings return `null` and fail open to ordinary grouping.

`Guid? null` means unsupported/not projectable; `Guid.Empty` remains a valid ID. Default singular entry objects are the corresponding `*.Empty` values (`source/Playnite/GamesCollectionViewEntry.cs:130-188`), so the fallback entry created for a game with no values naturally projects `Guid.Empty`; `selectedIds.Contains(projectedId.Value)` therefore includes `None` only when explicitly selected. Do not add a second mutable `GroupId` to `GamesCollectionViewEntry`, which could drift from the singular object populated by `GetAdvancedGroupedEntry` (`source/Playnite/GamesCollectionViewEntry.cs:273-359`).

Compose this through `protected virtual bool IsEntryVisible(GamesCollectionViewEntry entry) => true` in `BaseCollectionView`; its private predicate remains `game match && IsEntryVisible(entry)`, and only `DesktopCollectionView` overrides the hook and gates the pure predicate by the toggle. A throwaway logic prototype, since deleted, exercised every field plus exact hit/miss, selected/unselected `Guid.Empty`, text-only, mismatched, text-plus-ID, and unsupported cases; all produced the required fail-open/apply behavior.

## option-contract: Place State, UI, And Preset Wiring

Blocked by: intended-semantics, current-pipeline
Status: resolved
Type: Prototype

### Question

Should the setting live in `FilterSettings` or `ViewSettings`, and what exact binding/derived-enabled-state contract keeps the filter-panel checkbox, clear behavior, live JSON, SDK filter presets, and preset copy/apply paths consistent?

### Answer

Store `bool ShowSelectedGroupsOnly` (default `false`) on `FilterSettings`, not `ViewSettings`. It is a filter-panel preference that must clear with filters and be saved in every filter preset, independently of the preset dialog's optional "save view options" choice. Its setter follows the existing filter-property pattern (`OnPropertyChanged`; `OnFilterChanged(nameof(ShowSelectedGroupsOnly))`), but it is deliberately excluded from `FilterSettings.IsActive`: alone it neither matches games nor makes the filter indicator active. Losing applicability must not coerce it off; a checked preference may remain dormant while the checkbox is disabled, then become effective again when exact IDs and a matching grouping return. Only `ClearFilters` explicitly resets it.

Wire persistence in `source/Playnite/Settings/FilterSettings.cs`: reset/add it to the batched change list in `ClearFilters`, copy it in `AsPresetSettings` and `FromSdkFilterSettings`, and compare/set/add it in `ApplyFilter`. Add the same non-nullable property to SDK `FilterPresetSettings` in `source/PlayniteSDK/Models/FilterPreset.cs`, not to top-level `FilterPreset`. The resulting shapes are `config.json -> FilterSettings.ShowSelectedGroupsOnly` and `FilterPreset.Settings.ShowSelectedGroupsOnly`; JSON.NET writes the live boolean normally, while old config/preset data and plugin-created settings omit it and therefore deserialize/default to `false` without migration. Existing `MainViewModelBase.AddFilterPreset` (`filter.AsPresetSettings`) and `ApplyFilterPreset` (`filter.ApplyFilter(preset.Settings)`) then copy/apply it automatically, as do `IMainViewAPI.GetCurrentFilterSettings` and `ApplyFilterPreset(FilterPreset)`. `FilterPreset.CopyDiffTo` already compares/replaces the whole `Settings` object, so it needs no new branch.

Expose one Desktop presentation property in `source/Playnite.DesktopApp/ViewModels/DesktopAppViewModel.cs`: `CanShowSelectedGroupsOnly => SelectedGroupFilter.GetExactSelectedIds(AppSettings.FilterSettings, AppSettings.ViewSettings.GroupingOrder) != null`. Raise its `PropertyChanged` from the existing `FilterSettings_PropertyChanged` handler and when `ViewSettings_PropertyChanged` receives `GroupingOrder`; this reuses the `filter-contract` module instead of duplicating its ten-field switch. In `source/Playnite.DesktopApp/Controls/Views/FilterPanel.cs`, add the checkbox immediately after `UseAndFilteringStyle`, using `FilterPanelCheckBox`: bind `IsChecked` two-way to `AppSettings.FilterSettings.ShowSelectedGroupsOnly` and `IsEnabled` one-way to `mainModel.CanShowSelectedGroupsOnly`. Extend `SetToggleFilterWithTooltip` with an optional enabled binding (and show its tooltip while disabled). Use `LOCShowSelectedGroupsOnlyTitle` ("Show selected groups only") and `LOCShowSelectedGroupsOnlyTooltip` in `source/Playnite/Localization/LocSource.xaml`/`LocalizationKeys.cs`; keep the control visible when disabled and do not bind `IsEnabled` to the stored boolean.

The flag's `FilterChanged` event supplies the required collection refresh; `DesktopCollectionView` should gate `SelectedGroupFilter.IsEntryVisible` with `ShowSelectedGroupsOnly`, while the derived UI state uses the same module's applicability result. `FullscreenFilterSettings` inherits the property and shared presets may round-trip it there, but it stays inert because it is excluded from `IsActive` and no Fullscreen UI or collection predicate consumes it. A throwaway state prototype, since deleted, demonstrated enabled versus dormant checked state, text/mismatch/unsupported cases, clear, preset apply, and both JSON locations.

## verification-shape: Establish Test Seams And Cases

Blocked by: filter-contract, option-contract
Status: resolved
Type: Research

### Question

How should the entry-visibility rule and persistence behavior be made testable given the absence of `DesktopCollectionView` grouping tests, and which regression matrix proves all resolved semantics without relying primarily on WPF UI tests?

### Answer

Use three narrow automated seams instead of constructing the full WPF Desktop collection graph. Add `SelectedGroupFilterTests.cs` to `source/Tests/Playnite.DesktopApp.Tests` and exercise the pure `SelectedGroupFilter` interface with real `FilterSettings`, `InMemoryGameDatabase`, and projected `GamesCollectionViewEntry` objects. Cover all ten supported mappings with exact hit/miss and multiple-ID membership; selected and unselected `Guid.Empty`; and fail-open no-filter, empty-ID, text-only, text-plus-ID, mismatched, and unsupported cases. Add a small `BaseCollectionView` test subclass with a mocked database to invoke the collection predicate directly and prove the invariant `game match && IsEntryVisible(entry)`, including that a non-matching game stays hidden even when its projected group is selected. Do not add a second entry group-ID test seam or instantiate `DesktopCollectionView` for this matrix.

Extend `source/Tests/Playnite.Tests/Settings/FilterSettingsTests.cs` with the persistence matrix: default false; the flag alone excluded from `IsActive`; `PropertyChanged` and `FilterChanged` notifications; `ClearFilters` reset and batched field; `ExactIds` null/non-null semantics, existing-list identity, `Guid.Empty`, and notifications from both setters; `AsPresetSettings`/`FromSdkFilterSettings`/`ApplyFilter` true and false round-trips; live and SDK JSON true round-trips plus omitted-property false compatibility; and `FilterPreset.CopyDiffTo` carrying the nested setting. Existing `MainViewModelBase` preset paths are already covered indirectly by these conversion methods and need no new top-level field test.

Keep WPF coverage as a manual smoke matrix: checkbox presence, enabled-state transitions, dormant checked state, collection refresh, selected-only group membership/counts, `None`, OR/AND preservation, clear, preset save/apply, and Fullscreen inertness. The complete matrix is recorded in the [verification-shape asset](verification-shape.md). This gives automated coverage of the domain and persistence contracts while reserving UI checks for binding/template and actual WPF projection behavior.

## implementation-route: Produce An Implementation-Ready Plan

Blocked by: verification-shape
Status: resolved
Type: Research

### Question

What exact files, ordered changes, localization additions, compatibility considerations, and automated/manual checks form the lowest-risk implementation route for issue #4304?

### Answer

The lowest-risk route is to preserve both Desktop fan-out paths and add a
single post-match `BaseCollectionView` entry-visibility seam. Store the
preference in `FilterSettings`, expose exact-ID applicability through a
non-serialized `ExactIds` property, translate the current grouping field in a
pure Desktop-owned `SelectedGroupFilter`, and wire one disabled-aware filter
panel checkbox. Existing JSON defaults to false, `FilterMatcher` OR/AND
semantics remain unchanged, and `FilterPreset.CopyDiffTo` needs no change.

The complete ordered file plan, project inclusion requirements, compatibility
rules, and automated/manual verification route are recorded in
[implementation-route.md](implementation-route.md).
## Notes

Domain: Playnite Desktop library filtering and grouped-view projection.

Consult: `codebase-design` for the `BaseCollectionView`/`DesktopCollectionView` seam; `prototype` for contract tickets; `tdd` when implementation begins.

Canonical terms:
- **game match**: an underlying `Game` accepted by existing `FilterSettings` semantics.
- **group entry**: one `GamesCollectionViewEntry` projection of a game assigned to one grouping value.
- **selected-only grouping**: restricting visible group entries to exact selected IDs of the current grouping field while leaving game matching unchanged.

Useful paths:
- `source/Playnite/GamesCollectionView.cs:41-78`
- `source/Playnite.DesktopApp/DesktopCollectionView.cs:187-345`
- `source/Playnite/GamesCollectionViewEntry.cs:273-327`
- `source/Playnite.DesktopApp/Controls/Views/FilterPanel.cs:128-298`
- `source/Playnite/Settings/FilterSettings.cs:186-309`
- `source/PlayniteSDK/Models/FilterPreset.cs:52-115`
