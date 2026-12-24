# Axis B — differ logic & worth-doing

> **Historical, marked 2026-12-24.** Written on branch `filtered-grouping` before this work reached `master`. Line numbers and "current" code refer to that branch. The version on `master` re-sorts every grouped entry of a game, not only the first. See [ui-responsiveness.md](../ui-responsiveness.md) for what landed.

Scope: `DesktopCollectionView.Database_GameUpdated` O(N) per-game lookup
(`Items.FirstOrDefault(a => a.Game.Id == update.NewData.Id)` at
`source/Playnite.DesktopApp/DesktopCollectionView.cs:548`) — is the planned
O(1) Game.Id index worth doing, and what exact behavior must it preserve?

This is **static analysis only** — no timed profile was possible in this
environment, so the GO/NO-GO is argued from code structure and worst-case
batch sizes, not a measurement.

---

## Database_GameUpdated control flow

File: `source/Playnite.DesktopApp/DesktopCollectionView.cs`

```
543  private void Database_GameUpdated(object sender, ItemUpdatedEventArgs<Game> args)
544  {
545      var refreshList = new List<Game>();
546      foreach (var update in args.UpdatedItems)                         // <-- per updated game
547      {
548          var existingItem = Items.FirstOrDefault(a => a.Game.Id == update.NewData.Id);  // O(N) LINEAR SCAN
549          if (existingItem != null)                                    // missing entry → skipped silently
550          {
551              if (GetRelevantDataDiffer(update.OldData, update.NewData))  // grouping-relevant field changed?
552              {
553                  refreshList.Add(update.NewData);                     // accumulate, DO NOT touch entry here
554              }
555              else
556              {
557                  // Forces CollectionView to re-sort items without full list refresh.
558                  try { Items.OnItemMoved(existingItem, 0, 0); }       // re-sort HACK on the single entry
559                  catch (Exception e) { Logger.Error(e, "Items.OnItemMoved failed."); }   //560-567
568              }
569          }
570      }
571
572      if (refreshList.Count > 0)
573          Database_GamesCollectionChanged(this, new ItemCollectionChangedEventArgs<Game>(refreshList, refreshList));
574          // ^ NOTE: passes refreshList as BOTH AddedItems and RemovedItems
575  }
```

Key facts:
- The lookup at `:548` is a **plain LINQ `FirstOrDefault` over `Items`** — a linear
  scan with no short-circuit, no index. Average N/2 comparisons, worst N. Called
  once per element of `args.UpdatedItems`.
- **`existingItem` is a single entry, the FIRST match.** Under `ListGrouped`
  grouping, one Game.Id can have several entries (one per grouping id, e.g. one
  per Tag). `FirstOrDefault` finds only the first. See the dedicated section
  below — this is the load-bearing subtlety.
- `Database_GameUpdated` does **NOT** check `IgnoreDatabaseUpdates` or
  `IsEventsEnabled`. Confirmed by grep: neither symbol appears in
  `DesktopCollectionView.cs`, `GamesCollectionView.cs`, or
  `GamesCollectionViewEntry.cs`. Those flags only gate `DatabaseFilter`
  (`source/Playnite/Database/DatabaseFilter.cs:333,351`) and the
  `ItemCollection` event-raise itself
  (`source/Playnite/Database/Collections/ItemCollection.cs:598,616`) — both of
  which run *before* `ItemUpdated` is delivered to subscribers. So whenever the
  buffer flushes, this handler runs, including during library import / metadata
  / sorting-name flows that set `IgnoreDatabaseUpdates = true`
  (`MainViewModelBase.cs:756`, `DesktopAppViewModel.cs:539,584`).
- **No early-exit / no dedup**: the handler does not bail if `Items` is empty
  (it just finds nothing and the foreach body is a no-op that iteration), does
  not coalesce duplicate ids in `args.UpdatedItems`, does not cap the batch.
  The buffer at `ItemCollection.OnItemUpdated`
  (`source/Playnite/Database/Collections/ItemCollection.cs:614-639`) *does*
  coalesce repeated updates to the same id into one `ItemUpdateEvent` (keyed by
  `NewData.Id` in `ItemUpdatesEventBuffer`), so within one buffered batch an id
  appears at most once. Across separate flushes it can repeat.

The two branches:
- **Differ branch** (`refreshList.Add`): does nothing to the entry here. After
  the loop, hands `refreshList` to `Database_GamesCollectionChanged` as both
  Added and Removed items.
- **No-differ branch** (`Items.OnItemMoved(existingItem, 0, 0)`): a re-sort
  hack. `OnItemMoved` is defined at
  `source/PlayniteSDK/Collections/RangeObservableCollection.cs:47` — it calls
  `base.OnCollectionChanged(new NotifyCollectionChangedEventArgs(Move, obj, 0, 0))`.
  The `(0,0)` index args are deliberately bogus; the point is just to fire a
  `Move` collection-changed so WPF's `ListCollectionView` re-evaluates sort
  position for that item cheaply, without a full refresh. (The comment at
  `:564-565` and the try/catch note a known rare "out of range" WPF bug; the
  catch swallows it.)

`Database_GamesCollectionChanged` (`:578`) then:
- Remove phase (`:584-596`): builds `removeIds = HashSet<Guid>(refreshList
  .Select(a => a.Id))`, then `toRemove = Items.Where(a => removeIds.Contains(a.Id))`
  — note this uses the **entry's `Id`**, which for `GamesCollectionViewEntry` is
  `Game.Id` (`GamesCollectionViewEntry.cs:30`: `public Guid Id => Game.Id;`).
  So the remove phase removes **every** entry whose Game.Id is in refreshList,
  not just one per id. Disposes each and `Items.Remove(item)`.
- Add phase (`:598-642`): for each game in refreshList, under `ListGrouped`
  rebuilds ALL grouped entries for that game via `GetGroupingIds` +
  `GetAdvancedGroupedEntry` (the same logic as the initial `SetViewType`
  population at `:326-355`). Adds them one by one.

So the **differ path already correctly handles "all entries for a Game.Id"**
— the remove+rebuild in `Database_GamesCollectionChanged` is id-based and
multi-entry-aware. It is only the **no-differ path** in `Database_GameUpdated`
itself that is first-only.

---

## GetRelevantDataDiffer summary

File: `DesktopCollectionView.cs:490-541`. A big switch on
`viewSettings.GroupingOrder`. Returns `true` ("relevant data differs") when the
field that the current grouping depends on changed between `oldData` and
`newData`. The grouping-relevant change is what forces a full remove+rebuild
(via the `refreshList` → `Database_GamesCollectionChanged` path); anything else
falls through to the cheap `OnItemMoved` re-sort hack.

Groupings and their differ test:
- `None`, `Library` → always `false`. (Library grouping isn't really grouped;
  no field change ever triggers a rebuild — only the re-sort hack.)
- `Category`, `Genre`, `Developer`, `Publisher`, `Tag`, `Feature`, `Platform`,
  `Series`, `AgeRating`, `Region` (the **ListGrouped** multi-id fields) →
  `ViewType == ListGrouped && !GetGroupingIds(order, old).IsListEqual(GetGroupingIds(order, new))`.
  I.e. the *set* of grouping ids changed (a tag added/removed, etc.).
- `Source`, `CompletionStatus` (single-id, Standard view) →
  `ViewType == Standard && !GetGroupingId(order, old).Equals(GetGroupingId(order, new))`.
- `ReleaseYear`, `UserScore`, `CriticScore`, `CommunityScore`, `LastActivity`,
  `RecentActivity`, `Added`, `Modified`, `PlayTime`, `InstallationStatus`,
  `InstallSize` → direct scalar inequality (`old.X != new.X`).
- `Name` → `Name != Name || SortingName != SortingName`.
- `InstallDrive` → `IsInstalled != IsInstalled || InstallDirectory != InstallDirectory`.

**Practical read:** a "relevant" change is one that could move the game to a
different group or change its sort bucket. The overwhelmingly common bulk
operations (toggling Hidden/Favorite, setting CompletionStatus in bulk, install
size scan, sorting-name autofill, metadata download of cover/description) do
**not** touch the grouped field for most groupings — so they fall into the
no-differ branch and hit `OnItemMoved`, never the rebuild. That is exactly the
case where the `FirstOrDefault` cost is paid purely for the re-sort hack.

---

## Who triggers bulk Game updates (callers of Games.ItemUpdated)

`ItemUpdated` is raised by `ItemCollection.OnItemUpdated`
(`source/Playnite/Database/Collections/ItemCollection.cs:614-639`), which is
called from `Update(TItem)` (`:516`, single) and `Update(IEnumerable<TItem>)`
(`:568`, batched). When buffering is active (`BeginBufferUpdate` /
`BufferedUpdate`), updates are coalesced into `ItemUpdatesEventBuffer` keyed by
id and flushed as one event on `EndBufferUpdate` (`:641-671`). So the size of
`args.UpdatedItems` in one `Database_GameUpdated` invocation equals the number
of distinct Game ids touched inside one buffer scope (or 1 for an unbuffered
single update).

Real callers and their realistic worst-case batch sizes:

| Caller | File:line | Scope | Worst `updates.Count` per `Database_GameUpdated` |
|---|---|---|---|
| **Sorting-name autofill (whole library)** | `SettingsViewModel.cs:289-308` | `database.BufferedUpdate()` wrapping a `foreach over database.Games` | **= entire library** (every game with empty SortingName). The documented worst case. |
| **Sorting-name autofill (on import)** | `MainViewModelBase.cs:793-814`, `DesktopAppViewModel.cs:590-613` | `Database.BufferedUpdate()` over newly imported games | = count of newly imported games (can be hundreds after a big library add) |
| **Install-size scan** | `GamesEditor.cs:710-760`, `MainViewModelBase.cs:619-645` | `Database.BufferedUpdate()` / `Database.Games.BufferedUpdate()` over a game list | = size of selected/imported game set (hundreds) |
| **Mass hide / favorite / HDR / completion-status toggle** | `GamesEditor.cs:768-871` (Set/Hide/Favorite/HDR/CompletionStatus `List<Game>` overloads) | `Database.BufferedUpdate()` over the selection | = size of user selection (typically tens; power users can select thousands) |
| **Category bulk assign** | `CategoryConfigViewModel.cs:142-203` | `database.BufferedUpdate()` then `database.Games.Update(games)` (the batch overload) | = number of games in the multi-select category dialog |
| **Library import / store refresh** | `MainViewModelBase.cs:741-827` | sets `IgnoreDatabaseUpdates=true` (gates `DatabaseFilter` only, NOT this handler) and imports/updates | individual updates mostly unbuffered-per-game; but any `BufferedUpdate()` sub-scope flushes here too |
| **Metadata download** | `MetadataDownloader.cs:311-636` | **NO `BufferedUpdate` wrapper** — each `database.Games.Update(game)` at `:614` fires its own event | **1 per invocation** (one game at a time). Cheap per-call, but called in a tight loop so the handler is invoked N times. |
| **Single-game edits** | `GamesEditor.cs` many (SetHideGame, ToggleFavorite, …), `GameEditViewModel.cs:938`, `GameMenuViewModel.cs:180-206` | unbuffered single `Update(game)` | 1 |
| **Field-delete cascades** | `TagsCollection.cs:30`, `CategoriesCollection.cs:30`, `GenresCollection.cs:30`, etc. | `db.Games.Update(game)` per affected game, usually inside `database.BufferedUpdate()` | = number of games using that tag/category/genre |

**Realistic worst case for a single `Database_GameUpdated` call:** the whole
library, via `SettingsViewModel` sorting-name autofill
(`SettingsViewModel.cs:289`). For a user with ~5,000–10,000 games that is one
invocation with `updates.Count ≈ 5,000–10,000`, each doing an O(N) scan.

Note the **metadata-download** path is structurally different: it fires
`updates.Count == 1` many times. Total work is the same O(library × N) but it is
spread across many handler invocations (so per-invocation it never looks bad;
the cost shows up as aggregate CPU during a metadata download).

---

## Cost analysis

**N (Items.Count) worst case:**
- `Standard` view: `N = database.Games.Count` (one entry per game). Set by
  `SetViewType` at `:322-324`.
- `ListGrouped` view: `N = Σ_games (count of grouping ids for that game)`,
  because `SetViewType`/`Database_GamesCollectionChanged` emits one entry per
  `(game × grouping-id)` (`:326-353`, `:607-632`). The multiplier is the
  average number of ids per game for the grouped field:
  - Group by **Tag**: a game with 10 tags contributes 10 entries. Typical
    libraries average ~2–5 tags/game; power libraries can push higher.
  - Group by **Feature**, **Platform**, **Developer**, **Category** similarly
    fan out.
  - Worst case per game = that game's id-count for the field; whole-view N can
    be ~2×–5× the game count for Tag/Feature grouping, occasionally more.
- So `N` is in the same order as game count, with a grouping multiplier. For
  ~10k games grouped by Tag, `N` is plausibly 20k–50k.

**updates worst case:** `= database.Games.Count` (whole-library buffered op,
see `SettingsViewModel.cs:289`). Order ~10k.

**Total cost of `Database_GameUpdated` for one whole-library buffered op:**
- `O(updates × N/2)` average = `O(G × (G·m)/2)` where G = game count and m =
  grouping multiplier. For G=10k, m=2: `10,000 × 10,000 = 1e8` id-compare
  operations per whole-library op. For G=10k, m=4 grouped by Tag: `~2e8`.
- Each comparison is a `Guid` equality + one delegate/lambda invocation +
  property access (`a.Game.Id`). LINQ `FirstOrDefault` over
  `RangeObservableCollection` (which enumerates via `ObservableCollection`'s
  list) has non-trivial per-element overhead (iterator + lambda), easily tens
  of ns each. At ~10–30 ns/compare that is **~1–6 seconds of pure CPU on the UI
  thread** for a single whole-library sorting-name autofill under grouping.
- And it is **on the UI thread** (`ItemUpdated` is raised synchronously from
  `EndBufferUpdate`, which is called from the `using` dispose at the end of the
  buffered scope). The `SortableNameConverter` work itself runs on a background
  progress task, but the buffer flush — and therefore `Database_GameUpdated` —
  happens on whatever thread disposed the buffer. For
  `SettingsViewModel`/`DesktopAppViewModel`/`MainViewModelBase` these scopes
  are inside `ActivateGlobalProgress` background tasks for the *work*, but the
  `using` dispose (the flush) executes there too; the resulting
  `NotifyCollectionChanged` from `OnItemMoved` then marshals to the UI thread
  for WPF. Either way it is a large synchronous burst.

**Is `FirstOrDefault`'s average N/2 a real stall or negligible?**
- For the **common single-game update** (1 update, N up to ~tens of thousands):
  one N/2 scan ≈ 10k–25k compares ≈ sub-millisecond to a few ms. Negligible.
- For **bulk buffered ops** (whole-library sorting-name, bulk completion-status
  on a big selection, install-size scan): `updates × N/2` is the killer. This
  is the case the ticket is about. It is a genuine quadratic blowup and the
  index removes it entirely (O(1) lookup × updates = O(updates)).
- **Caveat on whether it is observed:** the bulk paths run under a global
  progress dialog, so a few extra seconds may be masked by the progress UI.
  That is likely why it has not been fixed before. But "masked by a progress
  spinner" is not the same as "cheap" — it still freezes the collection view
  and delays the operation, and on very large libraries the quadratic term
  dominates.

**Verdict on cost:** the per-call constant is real but only bites on the
buffered bulk paths. The fix is O(updates) instead of O(updates × N), so for
the whole-library case it is a strict, large win; for single-game updates it is
neutral. There is no scenario where the index makes things slower.

---

## The multi-entry-under-grouping subtlety (CRITICAL)

**Question:** under `ListGrouped`, one Game.Id maps to multiple `Items` entries
(one per grouping id). Does the current `FirstOrDefault`-only behavior mean
only ONE entry per updated game is ever touched in `Database_GameUpdated`?

**Answer: yes, and it is a latent behavioral split that the indexer must not
silently "fix":**

- **No-differ branch (the `OnItemMoved` re-sort hack):** `existingItem` is the
  *first* entry found for that Game.Id. `Items.OnItemMoved(existingItem, 0, 0)`
  fires a `Move` notification for **only that one entry**. The sibling entries
  for the same Game.Id (the other tags/platforms/etc.) get **no** re-sort
  notification. This is almost certainly a pre-existing minor bug — if a
  non-grouping field that affects sort order changes (e.g. Name, Playtime under
  a non-Name grouping), only the first grouped entry re-sorts within its group;
  the siblings stay in their old sort position until something else triggers a
  refresh. In practice it is rarely visible because most sort-affecting changes
  for common groupings also trip `GetRelevantDataDiffer` (taking the rebuild
  path), but it is not a guarantee (e.g. group by Category, sort by Playtime,
  update Playtime → `GetRelevantDataDiffer` returns `oldData.Playtime !=
  newData.Playtime`? **No** — Category is a ListGrouped field, its differ test
  is the CategoryIds set, so a playtime change takes the no-differ branch and
  only the first entry re-sorts).

- **Differ branch (refreshList → `Database_GamesCollectionChanged`):** this
  path is **already correct and multi-entry-aware**. The remove phase at
  `:584-596` does `Items.Where(a => removeIds.Contains(a.Id))` and removes
  *all* matching entries (entry `Id == Game.Id`), then the add phase rebuilds
  all grouped entries for that game. So when a grouping-relevant field
  changes, ALL grouped entries for the game are torn down and rebuilt. The
  `FirstOrDefault` first-only behavior here is harmless because the actual
  multi-entry work is done by the id-based remove+rebuild, not by
  `existingItem`.

**What the new O(1) lookup MUST do to be behavior-preserving:**

The indexer maps `Game.Id → entries`. Under `ListGrouped` that is a
**one-to-many** mapping. The safe, strictly behavior-preserving choice is:

> **Replicate "first entry only" for the no-differ `OnItemMoved` branch, and
> keep using the refreshList/rebuild path unchanged for the differ branch.**

Concretely, the new code should, for each update:
1. Look up the entries for `update.NewData.Id` (O(1)).
2. If the lookup is empty → skip (preserves the `existingItem != null` guard).
3. If `GetRelevantDataDiffer(...)` → add `update.NewData` to `refreshList`
   exactly as today. **Do not** try to optimize the remove/add here; let
   `Database_GamesCollectionChanged` keep doing its id-based multi-entry
   rebuild. (The lookup result is not even needed for this branch — only the
   "does any entry exist?" check is. Preserves current behavior precisely.)
4. Else (no-differ) → call `Items.OnItemMoved(firstEntry, 0, 0)` on the
   **first** entry only, matching `FirstOrDefault`. Optionally also fire it for
   every sibling entry — this would *fix* the latent re-sort bug described
   above, but it is a **behavior change**, not a preservation, and it would
   multiply the number of `Move` notifications (more WPF work). **Flag this as
   a decision for the implementer**: "first-only" is the safe drop-in; "all
   entries" is a correctness improvement that needs sign-off because it
   changes notification volume.

**Do NOT** make the indexer return only one entry and then use it for both
branches as if that is the whole set — that would be correct for the no-differ
branch but would risk someone later "optimizing" the differ branch to skip the
rebuild, which would drop sibling entries. Keep the differ branch on the
refreshList/rebuild path.

---

## Behavioral invariants the O(1) lookup must preserve

1. **Empty-lookup skip:** if no entry has `Game.Id == update.NewData.Id`, the
   update is silently ignored (no refreshList add, no `OnItemMoved`). The new
   code must preserve this — a missing-from-view game must not suddenly
   trigger a rebuild or an exception. (Today: `if (existingItem != null)`.)

2. **Differ branch must keep going through `refreshList` +
   `Database_GamesCollectionChanged`**, not mutate entries inline. The
   `refreshList.Add(update.NewData)` and the post-loop
   `Database_GamesCollectionChanged(this, new
   ItemCollectionChangedEventArgs<Game>(refreshList, refreshList))` (note:
   refreshList passed as BOTH AddedItems and RemovedItems) must remain
   unchanged. The remove+rebuild there is the only thing that correctly
   handles multi-entry grouping.

3. **No-differ branch must keep calling `Items.OnItemMoved(entry, 0, 0)`** with
   the exact `(0, 0)` bogus indices, inside the existing `try/catch` that logs
   "Items.OnItemMoved failed." (`:557-567`). The catch for the known WPF "out
   of range" bug must remain. Do not "improve" the indices.

4. **Order of side effects is unchanged:** the loop must process
   `args.UpdatedItems` in order, accumulate `refreshList`, and only call
   `Database_GamesCollectionChanged` **once** after the loop if
   `refreshList.Count > 0`. Do not call it per-update. Do not move the
   `OnItemMoved` calls to after the rebuild.

5. **`OnItemMoved` fires only for entries that currently exist in `Items`.**
   The indexer must return the live entry objects (not stale references), so
   the `Move` notification carries the right object reference into WPF.

6. **Index maintenance must stay in lockstep with `Items` mutations.** Every
   place that adds/removes entries must update the index:
   `SetViewType` (`:319-355`, `Items.AddRange`/rebuild),
   `ClearItems` (`:361-372`), and `Database_GamesCollectionChanged`
   (`:584-642`, per-item `Items.Remove` and `Items.Add`). Note the code's own
   warning at `:580-582`: `*Range` methods must NOT be used on `Items` because
   of a WPF virtualization bug — so adds/removes are one-at-a-time, which is
   actually convenient for index maintenance. A stale or out-of-sync index is
   the single biggest regression risk (it would make `OnItemMoved` fire on a
   detached entry, or skip a live one).

7. **Buffering/dedup semantics unchanged:** the handler already receives at
   most one `ItemUpdateEvent` per id per flush (the buffer coalesces in
   `ItemUpdatesEventBuffer`). The indexer does not need to dedup; it must just
   not assume a Game.Id appears at most once in `Items` (it can appear many
   times under `ListGrouped`).

8. **No new exceptions:** `FirstOrDefault` returns null on miss (no throw).
   The indexer lookup must likewise return an empty/missing result on miss,
   not throw `KeyNotFoundException`, or the whole batch aborts.

---

## Go/no-go recommendation

**GO — do it, as a low-risk drop-in, with one explicit decision flagged.**

Why GO:
- The quadratic `O(updates × N)` is real and bounded only by library size.
  The whole-library sorting-name autofill (`SettingsViewModel.cs:289`) and
  bulk completion-status/tag/category operations hit it hardest. On a ~10k
  library under Tag grouping, one buffered flush can be ~1e8 compares —
  seconds of UI-thread-adjacent CPU that a `Dictionary<Guid, …>` reduces to
  ~1e4 lookups.
- The fix is local to `DesktopCollectionView` (index on `Items` + maintenance
  in the three mutation sites). No public API change. The differ/rebuild path
  does not even need the index — only the existence check and the no-differ
  branch do.
- There is no scenario where O(1) lookup is slower than O(N). Worst case for
  the change is "no measurable improvement" on small libraries; best case is
  eliminating a multi-second stall on large ones.

**Single biggest risk: index/`Items` desync** (invariant 6). If the index is
not updated on every `Items.Add`/`Remove`/`Clear`/`SetViewType` rebuild, the
no-differ `OnItemMoved` will fire on a stale entry reference (harmless-looking
but a WPF no-op or the swallowed "out of range" exception) or, worse, skip a
live entry so it never re-sorts. Mitigation: build the index as a derived view
over the same entry objects, populated in lockstep, and assert/throw on
double-add of the same reference if helpful. The `RangeObservableCollection`
already forces one-at-a-time adds/removes (the `*Range` ban at `:580-582`),
which makes synchronization straightforward.

**Decision to flag to the implementer (not blocking, but call it out):**
under `ListGrouped`, the current code re-sorts only the FIRST entry per game on
a non-grouping sort-affecting change. Replicating first-only is the strictly
behavior-preserving choice; re-sorting ALL sibling entries for the same Game.Id
would fix a latent minor sorting bug but changes notification volume and
needs explicit sign-off. Recommend ship first-only now, file the sibling
re-sort as a separate follow-up.
