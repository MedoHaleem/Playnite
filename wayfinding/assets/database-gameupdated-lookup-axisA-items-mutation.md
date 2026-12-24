# Axis A — Items mutation sites

> **Historical, marked 2026-12-24.** Written on branch `filtered-grouping` before this work reached `master`. Line numbers and "current" code refer to that branch. The index was built by updating it at each site, not with the subscription recommended at the end. See [ui-responsiveness.md](../ui-responsiveness.md) for what landed.

Scope: every site that mutates `BaseCollectionView.Items`
(`RangeObservableCollection<GamesCollectionViewEntry>`, declared at
`source/Playnite/GamesCollectionView.cs:47`) for the `DesktopCollectionView`
subclass. The planned `Dictionary<Guid, List<GamesCollectionViewEntry>>`
id→entries index must be updated at every such site or it silently drifts.

Key fact that simplifies the whole axis: `GamesCollectionViewEntry.Id` is
defined as `=> Game.Id` (`source/Playnite/GamesCollectionViewEntry.cs:30`),
so the index key is trivially available at every site that has an entry in
hand. The Game.Id is never "missing".

## Mutation sites

DesktopCollectionView (the in-scope subclass) — every site the implementer
must keep the index in sync with:

| # | Method | file:line | operation | Game.Id available? | multi-entry-under-grouping? | thread context |
|---|--------|-----------|-----------|-------------------|------------------------------|----------------|
| 1 | `SetViewType` (Standard branch) | DesktopCollectionView.cs:323 | AddRange many | yes (entry.Id) | NO — one entry per game | UI thread, synchronous (called from ctor / ViewSettings_PropertyChanged → RefreshView path, ultimately from `set ViewType` at line 78 and `SetViewDescriptions` at 107) |
| 2 | `SetViewType` (ListGrouped branch) | DesktopCollectionView.cs:327 | AddRange many | yes (entry.Id) | **YES — one game fans out to N entries sharing the same Game.Id** (one per grouping-id; lines 333–345) | UI thread, synchronous |
| 3 | `ClearItems` | DesktopCollectionView.cs:370 | Clear all (preceded by per-entry Dispose at 365–368) | yes, but Clear discards them | n/a (clears the whole index) | UI thread, synchronous; called only from `SetViewType` at line 319 |
| 4 | `Database_GamesCollectionChanged` (remove path) | DesktopCollectionView.cs:593 | Remove one (inside a `foreach` over `toRemove`) | yes (`item.Id`, used to build `removeIds` HashSet at 586) | **YES** — under ListGrouped the same Game.Id maps to multiple entries; the `toRemove` query at 587 selects ALL entries whose Id is in `removeIds`, so the loop removes every grouped sibling. Index must remove the whole bucket for that Id (or decrement it per entry removed). | Thread of the database change, which can be a background thread (see Thread-safety) |
| 5 | `Database_GamesCollectionChanged` (add path) | DesktopCollectionView.cs:640 | Add one (inside a `foreach` over `addList`) | yes (`item.Id`) | **YES** — under ListGrouped the `addList` for a single game already contains multiple entries (built at 608–631), all sharing the same Game.Id | Thread of the database change, which can be a background thread (see Thread-safety) |

Inherited from `BaseCollectionView` (affect the index field because they touch
the `Items` reference itself):

| # | Method | file:line | operation | Game.Id available? | multi-entry? | thread context |
|---|--------|-----------|-----------|-------------------|--------------|----------------|
| 6 | `BaseCollectionView` constructor | GamesCollectionView.cs:47 | reassignment — `Items = new RangeObservableCollection<...>()` | n/a — empty collection | n/a | UI thread; runs once during construction. Index should be (re)created empty here. |
| 7 | `BaseCollectionView.Dispose` | GamesCollectionView.cs:56 | reassignment — `Items = null` | n/a | n/a | UI thread; runs once on teardown. Index should be cleared/dropped here. |

Sites that touch `Items` but are NOT membership changes (the implementer can
safely IGNORE these for index maintenance — listed so they are not mistaken
for sites that need updating):

| Method | file:line | what it does | why it does not affect the index |
|--------|-----------|--------------|----------------------------------|
| `Database_GameUpdated` | DesktopCollectionView.cs:560 | `Items.OnItemMoved(existingItem, 0, 0)` | Raises a **Move** NotifyCollectionChanged event with index==oldIndex==0. It is a no-op move used only to force `ListCollectionView` to re-sort. Membership and the id→entries mapping are unchanged. |
| `DoGroupDbObjectsUpdate` | DesktopCollectionView.cs:473 | iterates `Items.Where(...)` and calls `item.OnPropertyChanged(...)` | Read-only iteration + property notification. No add/remove. |
| `Database_GameUpdated` lookup | DesktopCollectionView.cs:548 | `Items.FirstOrDefault(a => a.Game.Id == ...)` | This is the O(N) lookup the ticket is replacing. After the fix it becomes the index consumer; it does not itself mutate `Items`. |

Indirect path worth flagging: when `Database_GameUpdated` finds that
`GetRelevantDataDiffer` is true (DesktopCollectionView.cs:551–554), it does
NOT re-add/replace inline — it delegates by calling
`Database_GamesCollectionChanged(this, new ItemCollectionChangedEventArgs<Game>(refreshList, refreshList))`
(line 574), passing the SAME game in both Added and Removed lists. So the
real membership churn for "a game's grouping-relevant data changed" flows
through sites #4 and #5 above, not through a separate site. The implementer
does NOT need a sixth site for `Database_GameUpdated` itself — only the
index-based lookup at line 548.

## RangeObservableCollection.AddRange behavior

Defined at `source/PlayniteSDK/Collections/RangeObservableCollection.cs`.

- `AddRange` (lines 59–74): sets `suppressNotification = true`, calls the
  base `Add(item)` for each item (which mutates the underlying
  `ObservableCollection<T>` storage), then sets `suppressNotification = false`
  and raises **a single `NotifyCollectionChangedAction.Reset` event** (line
  73). It does NOT raise per-item Add events, and the Reset event carries no
  item list.
- `RemoveRange` (lines 80–95): same pattern — suppresses per-item Remove
  events and raises a single Reset. (Not currently used on `Items`, but
  exists on the type.)
- `OnItemMoved` (lines 47–53): raises a Move event. Used by both
  DesktopCollectionView.cs:560 and FullscreenCollectionView.cs:74.
- `OnCollectionChangedPublic` (lines 24–27): escape hatch to raise an
  arbitrary event; not used on `Items` anywhere in the codebase.

Implication for an index maintained via a CollectionChanged handler:
**AddRange raises Reset, which tells you nothing about which items were
added.** A handler-driven index would have to fully rebuild on Reset. This
matters because `SetViewType` (the bulk materialization path, sites #1/#2)
relies on AddRange.

## Collection-changed listeners

There is **no existing handler on `Items.CollectionChanged`** anywhere in
the codebase. Grep for `Items.CollectionChanged` / `CollectionChanged +=`
returns only:
- the `Items` field declaration,
- unrelated collections (`SidebarItems`, `EditingGame.Links`,
  `EditingGame.Roms`, `EditingGame.GameActions`, grid `Columns`, etc.),
- the database-level `ItemCollectionChanged` events on
  `Database.Games` etc. (a DIFFERENT event on a DIFFERENT object — not
  `Items`).

The only consumer of `Items`' collection changes is the WPF framework:
`BaseCollectionView` constructor builds `CollectionView` via
`CollectionViewSource.GetDefaultView(Items)` (GamesCollectionView.cs:49),
and `ListCollectionView` subscribes internally. That subscription is opaque
and not reusable.

So: there is no single shared handler the index can piggyback on. The
choice is between (a) hand-instrumenting each site, or (b) adding a NEW
`Items.CollectionChanged += ...` subscription in the
`BaseCollectionView` constructor.

## Thread-safety

**Corrected 2026-12-24.** This section used to say that `Items` is never
mutated off the UI thread and that the index needs no locking. That is wrong.

- `ItemCollection.OnCollectionChanged` and `OnItemUpdated` raise their events
  inline, on whatever thread changed the database.
- Some of those threads are background threads. Library updates run in
  `Task.Run` (`source/Playnite/ViewModels/MainViewModelBase.cs`) and so does
  metadata download (`source/Playnite/Metadata/MetadataDownloader.cs`). Both
  call `Games.Update`, so the view's handlers, `Items` and the index are used
  from those threads too.
- `DesktopAppViewModel` calls
  `BindingOperations.EnableCollectionSynchronization(GamesView.Items, gamesLock)`.
  That only covers WPF's own access. No Playnite code takes `gamesLock`.
- `entryIndex` in `DesktopCollectionView` is a plain `Dictionary` without a
  lock.

Verdict: **don't assume a single thread.** Code that handles these events must
marshal to the UI thread before it touches a control.

A stress run on 2026-12-24 (12 seconds, background updates against UI edits and
grouping changes) ended with no missing or wrong entries. That is too short to
rule out a race. Changing the grouping during updates threw
`KeyNotFoundException` 5 times in about 23,000 updates, in
`Database_GamesCollectionChanged`. The likely source is
`groupTypes[viewSettings.GroupingOrder]`, a lookup that upstream has as well.

## Other BaseCollectionView subclasses

Grep for `: BaseCollectionView` finds three subclasses:

1. `DesktopCollectionView` (`source/Playnite.DesktopApp/DesktopCollectionView.cs:16`) — in scope; sites #1–#5 above.
2. `FullscreenCollectionView` (`source/Playnite.FullscreenApp/FullscreenCollectionView.cs:14`) — **out of scope per the ticket/map**, but it has the SAME mutation pattern: `Items.AddRange` in its ctor (line 32), `Items.Remove` in a loop (line 94), `Items.Add` in a loop (line 109). If the index lives in the `BaseCollectionView` base class (recommended — see Verdict), the Fullscreen view gets it for free with no extra work, and its `Database_GameUpdated` FirstOrDefault (line 70) is the same O(N) pattern that would benefit identically. Worth flagging to the implementer as a bonus win, not a required change.
3. `TestCollectionView` (`source/Tests/Playnite.Tests/GamesCollectionViewTests.cs:25`) — a minimal test stub. It calls `view.Items.Add(entry)` directly in tests (lines 112, 129, 145, 163) rather than going through production paths. If the index is maintained via a CollectionChanged subscription it will pick these up automatically; if hand-instrumented it will not, and the tests would need updating only if they assert on the index (they currently do not).

## Verdict

The implementer has two viable architectures. Recommendation: **subscribe to
`Items.CollectionChanged` from the `BaseCollectionView` constructor**, not
hand-instrument every site.

Reasoning:

- **Hand-instrumenting requires touching 5 production sites** (#1–#5), each
  with subtly different shape (single-Add loop, single-Remove loop, two
  AddRange bulk paths, one Clear). The ListGrouped multi-entry-per-game
  invariant must be re-implemented correctly at #2, #4, and #5. Easy to get
  right in isolation, easy to miss when a future site is added. The Move
  event at site-560 and the read-only iteration at site-473 must NOT be
  touched — a footgun.

- **A CollectionChanged subscription (one line in the base ctor at
  GamesCollectionView.cs:47–49) handles all current and future sites
  automatically**, including any new subclass (Fullscreen gets the lookup
  for free). The handler needs to:
  - `Add` (single item, with the item in `NewItems`): append to
    `index[item.Id]`.
  - `Remove` (single item, with the item in `OldItems`): remove from
    `index[item.Id]`; drop the bucket if empty.
  - `Reset` (raised by `AddRange`/`RemoveRange` and by `Clear`): **rebuild
    the entire index** from the current `Items` contents. This is O(N) but
    only fires on bulk materialization (`SetViewType`) and explicit clear,
    which are already O(N) operations, so no asymptotic cost is added.
  - `Move`: ignore (no membership change). This correctly handles the
    `OnItemMoved` no-op at DesktopCollectionView.cs:560 without the
    implementer having to special-case it.
  - `Replace`: ignore or handle symmetrically; the current code never
    raises Replace, so it is defensive only.

- The subscription approach turns the "don't miss a site" correctness
  problem into a "handle the four NotifyCollectionChangedAction enum values
  once" problem — a smaller, more obviously-correct surface.

- Caveat to flag to the implementer: because `AddRange` raises Reset, the
  handler-driven index cannot avoid the O(N) rebuild on `SetViewType`. That
  is acceptable (SetViewType is already O(N) and rare — only on grouping
  field change, guarded by the early-return at DesktopCollectionView.cs:314).
  The hot path the ticket actually optimizes — `Database_GameUpdated`'s
  per-game lookup — uses only single-Add/single-Remove events with the item
  attached, so the handler updates the index incrementally and the lookup at
  line 548 becomes O(1).

If, despite the above, the implementer prefers hand-instrumenting, the
**complete and exhaustive list of sites to touch is #1–#5** above
(DesktopCollectionView.cs lines 323, 327, 370, 593, 640). Sites #6 and #7
(initialize / null the index field) are bookkeeping. Sites at 560 (Move) and
473 (read) must be left alone.
