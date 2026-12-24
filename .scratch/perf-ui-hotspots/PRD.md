# Spec: Desktop UI performance hotspots

Status: done
Integration branch: `perf/ui-hotspots` (branched from `selected-groups-filter`)

## Problem Statement

People with large libraries (thousands of games, many tags and genres) find the Playnite desktop app sluggish in day-to-day use:

- Every filter change (ticking a genre, typing in the name box) re-checks every game in the library on the UI thread. Each check also builds sorted lists of tags, genres, developers, and other fields the active filter never reads.
- Switching between games stutters. The background fade forces a full, blocking garbage collection on the UI thread, and quick scrolling queues decodes of large background images that are thrown away once a newer selection arrives.
- Image memory use and cache churn are worse than intended. The image memory cache over-counts its own size when two loads race on the same key, so it evicts early. It also re-sorts the whole cache on every insert once it reaches its limit.
- Bulk metadata edits (mass tag apply, sorting-name autofill, store refresh) slow down a lot in grouped views. Each updated game does a linear scan of every view entry, and every group-object rename runs a LINQ intersection per entry.
- Startup builds "used item" sets one game at a time, re-scanning the target collection on every call.
- When an add-on or a description template is slow, nothing reports it. The user sees a frozen UI and `playnite.log` gives no clue which add-on is to blame. The description view also re-reads its template from disk and re-renders once for every styling property it binds.

## Solution

A set of low-risk changes that keep behavior identical and make the desktop app responsive with big libraries:

- Filter matching only resolves a game's related objects (tag objects, genre objects, and so on) when a text-based filter on that field needs them. ID-based and inactive facets touch only the ID lists already on the game. One matcher is reused across a whole filter pass instead of being allocated per game.
- The image memory cache counts its size correctly and evicts in batches down to a low-water mark, so it sorts rarely instead of on every insert.
- The background fade control no longer forces garbage collection. It also ignores decode results for a selection that is no longer current.
- The desktop collection view keeps an index from game ID to its view entries. Per-game updates take constant time and reach every grouped entry of that game. Group-object updates use set membership.
- Startup gathers used IDs into sets first, then adds them to each used-item collection once.
- Add-on and script callbacks that run on the UI thread are timed. Any callback over a threshold is logged as a warning that names the add-on and the event. The description view caches template files and folds bursts of property changes into a single re-render.

## User Stories

1. As a user with a large library, I want ticking a genre in the filter panel to apply instantly, so that browsing by facet feels fluid.
2. As a user with a large library, I want typing in the name filter to not lag behind my keystrokes, so that search feels responsive.
3. As a user, I want filter results to stay exactly the same as before, so that a speed-up never hides or shows the wrong games.
4. As a user who filters by text inside a facet (for example typing part of a tag name), I want that text matching to keep working, so that partial-name facet filtering is unchanged.
5. As a user who uses "match all filters" (AND style), I want AND/OR semantics preserved for both ID and text facet filters, so that complex filters behave as before.
6. As a user who filters on "None" for a list field, I want games with no values in that field to still match, so that empty-field filtering is unchanged.
7. As a user who filters completion status "None", I want the legacy max-GUID handling preserved, so that issue #4406 does not regress.
8. As an add-on developer calling the SDK's filtered-games APIs, I want the same results as before, so that my add-on keeps working.
9. As a user, I want switching selected games to not hitch at the end of the background fade, so that navigation feels smooth.
10. As a user scrolling quickly through games, I want only the background of the game I land on to fade in, so that stale backgrounds don't flash out of order.
11. As a user scrolling quickly, I want superseded background decodes to stop holding memory, so that memory use stays low.
12. As a user on a 32-bit build with many covers, I want the image cache to use its full budget without phantom over-counting, so that covers aren't evicted and re-decoded early.
13. As a user scrolling a big grid, I want cache eviction to happen rarely and in batches, so that scrolling doesn't stutter on every new cover once the cache is full.
14. As a user, I want concurrent image loads of the same image to leave the cache size correct, so that memory accounting stays trustworthy over long sessions.
15. As a user clearing caches, I want the cache emptied and its size reset to zero without a forced full garbage collection, so that the clear doesn't freeze the UI.
16. As a user in a grouped view (for example grouped by tag), I want bulk metadata edits to finish quickly, so that mass edits don't freeze the app.
17. As a user in a grouped view, I want a game that appears under several groups to have all of its entries updated when the game changes, so that every group shows current data.
18. As a user, I want removing games to clear all their grouped entries efficiently, so that deletes on large libraries are fast.
19. As a user renaming a tag, genre, or company, I want affected entries to refresh quickly, so that renames don't stall in large libraries.
20. As a user with a large library, I want startup's used-items step to stay cheap, so that the main window becomes usable sooner.
21. As a user, I want the filter panel's "used items" lists to contain exactly the same entries as before, so that no filter options appear or disappear.
22. As a user troubleshooting a slow UI, I want `playnite.log` to name any add-on or script whose game-selected, startup, library-updated, or game-lifecycle callback took too long, so that I can find and disable the culprit.
23. As an add-on developer, I want a clear warning with my add-on's name, the event, and the elapsed time, so that I know which handler to optimize.
24. As a user, I want fast add-on callbacks to produce no extra log noise, so that logs stay readable.
25. As a user selecting games with long descriptions, I want the description view to render once per change rather than once per styling property, so that selection is snappier.
26. As a user, I want the description template file read from disk only once per path, so that selection doesn't hit the disk each time.
27. As a theme author, I want description rendering and template behavior to look identical, so that my theme still renders correctly.
28. As a maintainer, I want automated tests at the existing database-filter seam, the memory-cache seam, and the desktop-collection-view seam, so that these optimizations can't silently change behavior.

## Implementation Decisions

**Filter matching (`FilterMatcher` / `GameDatabase` filter API)**
- The facet helpers stop taking resolved related-object lists as eager arguments. They take a lazy accessor (or the game plus a selector) and call it only on the text-filter branch, after `filter == null || !filter.IsSet` has already returned true. ID branches use only the game's ID lists. The visible effect is the same: the same games match.
- `GetGameMatchesFilter(Game, FilterSettings, bool)` reuses a cached matcher instead of allocating one per call. Follow the design already worked out in `wayfinding/assets/filter-matcher-reuse.md`:
  - Cache keyed by the `FilterSettings` reference in a `ConditionalWeakTable`.
  - Two slots, fuzzy and non-fuzzy.
  - `null` settings take the uncached path.
  - The matcher must keep reading live settings and never snapshot them.

  The signature stays the same, so `IGameDatabaseMain` mocks and `InMemoryGameDatabase` are unaffected.
- Out of this item: hash-set caching of the filter's own ID lists (already rejected in the wayfinding map) and fuzzy-name string work.

**Image memory cache (`MemoryCache`)**
- Size accounting changes only when an insert or removal actually succeeds. A failed `TryAdd` on an existing key leaves the size unchanged.
- Eviction runs under a lock and evicts least-recently-accessed entries until size ≤ a low-water mark (85% of the limit). It then stays idle until the limit is crossed again.
- `Clear` empties the cache and resets the size without calling `GC.Collect`.
- The public API (`TryAdd`, `TryGet`, `TryRemove`, `Clear`, the constructor) keeps the same signatures. Add a read-only current-size property so tests can observe accounting.

**Background fade control (`FadeImage`)**
- Remove the forced `GC.Collect` from the fade-out completion handler.
- Each source load captures the requested source. After the background decode completes, the result is dropped if a newer source was requested in the meantime: no source assignment, no storyboard. Skip decoding entirely if the request is already stale when the worker starts.

**Desktop collection view (`DesktopCollectionView`)**
- Maintain `Dictionary<Guid, List<GamesCollectionViewEntry>>` from game ID to all its entries. Update it by hand at every `Items` mutation site: view rebuild, clear, removal, addition. Don't use `CollectionChanged`, because the range add raises `Reset`. Design and mutation-site inventory: `wayfinding/assets/database-gameupdated-lookup.md`.
- The game-updated handler looks entries up through the index.
  - Differ path: unchanged. The game is removed and re-added through the existing collection-changed path.
  - No-differ path: applies the existing re-sort nudge to **every** entry of the game, not just the first. This deliberately fixes the latent grouped-sibling bug noted in the wayfinding map. The user wants all grouped entries updated (story 17).
- Removal uses the index instead of scanning `Items`.
- Group-object updates build the updated IDs as a `HashSet<Guid>` and test membership with `Overlaps`/`Contains` instead of LINQ `Intersect`.

**Used-items loading (`GameDatabase.LoadUsedItems`)**
- Gather valid IDs per field into local `HashSet<Guid>` sets over one pass through the games, then call each used-collection's add-missing once. The resulting used-item contents are identical.

**Add-on callback timing (`ExtensionFactory`)**
- Wrap each per-script and per-plugin invocation in the UI-thread fan-out methods with a stopwatch: game selected, application started/stopped, library updated, game starting/started/stopped/installed/uninstalled/install-cancelled/startup-cancelled.
- If one invocation exceeds a threshold, log a warning that names the add-on (or script), the event, and the elapsed milliseconds. Default threshold: 50 ms for game-selected, 500 ms for the others.
- Don't change exception handling or call order.
- A small reusable helper for "time this and warn if slow" is fine. It can extend the existing `ExecutionTimer` with an optional threshold and log level, as long as existing `ExecutionTimer` usages behave the same.

**Description view (`HtmlTextView`)**
- Cache template file contents in a static dictionary keyed by full path, so repeat template-path assignments don't re-read the disk.
- Property-change handlers schedule one deferred re-render on the dispatcher at `Loaded` priority instead of rendering synchronously each time. A burst of changes in one dispatcher turn produces one render.
- Partial-load behavior and output stay the same.

**General**
- No public SDK API changes.
- No threading-contract changes beyond the deferred description render.
- Keep all existing comments.
- New test files in SDK-style test projects are picked up automatically. Check each test `.csproj` before assuming either way.

## Testing Decisions

- Good tests here assert externally observable behavior through the highest existing seam: which games match, cache contents and size, view entries after database events. Never assert private structure such as "an index exists" or "a lambda was not invoked".
- **Seam 1: database filter API.** Extend `GameLibraryFilterTests` (real `TestGameDatabase` on a temp dir).
  - Pin current results for ID facets, text facets, AND/OR, "None" (`Guid.Empty`) selections, and completion-status max-GUID.
  - Add a reuse test: mutate the same `FilterSettings` instance between two `GetGameMatchesFilter` calls and assert the second call sees the new values.
- **Seam 2: `MemoryCache` public API.** New `MemoryCacheTests` in `Playnite.Tests`.
  - Size after add/remove.
  - A duplicate-key `TryAdd` returns false and leaves the size unchanged.
  - Crossing the limit evicts least-recently-accessed items down to ≤ the low-water mark.
  - A recently accessed item survives eviction.
  - `Clear` empties the cache and zeroes the size.
  - An item larger than the limit is rejected.
- **Seam 3: `DesktopCollectionView` driven by real `GameDatabase` events.** New test in `Playnite.DesktopApp.Tests`, using the existing `TestsSetupClass` and the same DB setup as `GameLibraryFilterTests`.
  - Grouped by Tag, a game with two tags yields two entries.
  - Updating the game's name raises property change on both entries, or both entries reflect the new name.
  - Changing a game's tags rebuilds its entries to the new tag set.
  - Removing the game removes all its entries.
  - Adding a game adds its entries.
  - Renaming a tag refreshes the affected entries.
  - The ungrouped view keeps one entry per game.
  - If constructing `DesktopCollectionView` needs an `ExtensionFactory`, build a minimal real one, or use whatever the existing DesktopApp tests do.
- `LoadUsedItems`: covered through existing `GameDatabaseTests` plus one added assertion that the used-item collections after open equal the expected set for a seeded DB.
- `FadeImage`, `HtmlTextView`, and `ExtensionFactory` timing: no unit tests (WPF control and log side effects). Verify by building plus a manual smoke check, listed in each ticket.
- Build: `MSBuild.exe source\Playnite.slnx /restore /t:Build /p:Configuration=Debug /m`. MSBuild path: `C:\Program Files (x86)\Microsoft Visual Studio\18\BuildTools\MSBuild\Current\Bin\MSBuild.exe`.
- Test runner: `source\packages\NUnit.ConsoleRunner.3.20.0\tools\nunit3-console.exe <test dll> --where "class =~ <Fixture>"`.

## Out of Scope

- Moving database open, used-items loading, or entry materialization to a background thread.
- Async image rescaling to remove the STA `.Wait()` in the custom scaler path, and removing its BMP round-trip.
- A priority image-loader service.
- Rewriting the filter engine or collection view virtualization.
- Fuzzy-name matching cost, per-game scratch hash sets, batching property-change storms, narrowing the group-rename refresh scope.
- Fullscreen-specific changes beyond what shared code naturally gets.
- Deploying to the installed distribution.

## Further Notes

- Research and prior designs: `wayfinding/ui-responsiveness.md` and `wayfinding/assets/*.md`, especially `filter-matcher-reuse.md`, `database-gameupdated-lookup.md`, and `filter-refresh-profile.md`. Those designs were written on another branch, before this work. The parts this spec covers are on `master` now, so read the code for the current state.
- Wall-clock before/after numbers need a real large library and are a human follow-up.
