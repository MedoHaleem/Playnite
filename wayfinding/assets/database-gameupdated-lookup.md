# database-gameupdated-lookup — implementation record

> **Historical, marked 2026-12-24.** Written on branch `filtered-grouping` before this work reached `master`. Line numbers and "current" code refer to that branch. It landed in `f158ccbe` in a different shape: `GetEntryByGameId` doesn't exist, and every grouped entry of a game is re-sorted, not only the first. `DesktopCollectionViewTests` covers it. See [ui-responsiveness.md](../ui-responsiveness.md) for what landed.

Status: **landed.** The rest of this file describes the branch version.

## What changed

`source/Playnite.DesktopApp/DesktopCollectionView.cs`
- Added `Dictionary<Guid, List<GamesCollectionViewEntry>> entryIndex` field.
- Added `IndexAdd(entry)`, `IndexRemove(entry)`, `RebuildEntryIndex()`, and
  `GetEntryByGameId(gameId)` helpers.
- `Database_GameUpdated` (`:627`): replaced `Items.FirstOrDefault(a => a.Game.Id == ...)` with
  `GetEntryByGameId(...)` → O(1) instead of O(N).
- Wired the index into all 5 `Items` mutation sites (see below).

## Why hand-instrument, not subscribe to CollectionChanged

Investigated both (Axis A asset). `RangeObservableCollection.AddRange` raises only a
`NotifyCollectionChangedAction.Reset` (`RangeObservableCollection.cs:73`), and Reset carries no
`NewItems`/`OldItems` (they're null). So a CollectionChanged subscriber would be forced to do a
full O(N) rebuild from `Items` on every AddRange — including a double rebuild on view-type switches
(Clear→Reset, then AddRange→Reset). Hand-instrumenting the 5 sites is explicit, has zero opacity,
and matches the existing mutation pattern. The subscription approach's only real advantage (free
coverage for `FullscreenCollectionView`) doesn't justify the Reset-rebuild cost and the hidden
complexity.

## The 5 mutation sites (all instrumented)

| Site | file:line | operation | index update |
|---|---|---|---|
| `SetViewType` (after AddRange) | `:367` | bulk add | `RebuildEntryIndex()` (full rebuild) |
| `ClearItems` | `:380` | clear all | `entryIndex.Clear()` |
| `Database_GamesCollectionChanged` remove loop | `:673` | remove one | `IndexRemove(item)` |
| `Database_GamesCollectionChanged` add loop | `:721` | add one | `IndexAdd(item)` |
| base ctor / Dispose (`GamesCollectionView.cs:47/56`) | — | reassign (empty/null) | n/a — empty at ctor; dies at Dispose |

Verified: no external code mutates `.Items` on the view; no subclasses of
`DesktopCollectionView`; `ClearItems()` is only called from `SetViewType`.

## Why the index is 1-to-many

`GamesCollectionViewEntry.Id => Game.Id` (`GamesCollectionViewEntry.cs:30`), and under
`ListGrouped` one game produces one entry per grouping-id (SetViewType `:335-362`), so the same
Game.Id legitimately maps to multiple entries. The value is `List<GamesCollectionViewEntry>`.

## Behavior preserved (invariants, from Axis B)

1. **Empty-lookup skip** — `GetEntryByGameId` returns `null` for a missing id (not throw),
   preserving `if (existingItem != null)`.
2. **Differ branch unchanged** — still accumulates to `refreshList`, calls
   `Database_GamesCollectionChanged` once post-loop (remove-all + rebuild-all for the id).
3. **No-differ branch unchanged** — still `Items.OnItemMoved(existingItem, 0, 0)` inside the
   existing try/catch, same `(0,0)` indices.
4. **First-only preserved** — `GetEntryByGameId` returns `bucket[0]`, matching the old
   `FirstOrDefault` semantics. See the latent-bug note below.
5. **Remove/add through the refresh cycle stays in sync** — when `Database_GameUpdated` delegates to
   `Database_GamesCollectionChanged` (refreshList as both Added & Removed), IndexRemove fires for
   each removed entry, then IndexAdd for each rebuilt entry.

## Latent bug surfaced (NOT fixed here — follow-up ticket)

Under `ListGrouped`, the old `FirstOrDefault` found only the FIRST entry for a game. In the
no-differ branch, that meant `OnItemMoved` (re-sort nudge) fired on only one of a game's several
grouped entries — the siblings didn't get re-sorted. The new code intentionally **preserves this
first-only behavior** to stay strictly behavior-identical (the map's constraint). A follow-up ticket
should decide whether to re-sort ALL sibling entries; that changes notification volume and needs
sign-off. Filed as `grouped-entry-sibling-resort` on the map.

## Testing decision (honest)

`DesktopCollectionView` has **no existing unit-test coverage** in the suite — it's never constructed
(it requires `ExtensionFactory`, which is never instantiated in tests, plus an STA thread, and its
ctor wires 14 DB event handlers). The index is a trivial dictionary mirror (add/remove/rebuild);
inventing a heavy one-off fixture to test it would itself be unreviewable scaffolding.

Verification path (handoff):
1. **Build** `source/Playnite.slnx` (VS/MSBuild, .NET FW 4.6.2) — must compile.
2. **Existing suite** — `Playnite.Tests` + `Playnite.DesktopApp.Tests` must pass with no regressions
   (the change is additive to DesktopCollectionView and touches no tested path).
3. **Manual smoke** (Desktop mode): with a grouped view, trigger a bulk game update
   (e.g. store metadata refresh, or mass completion-status apply) and confirm entries still
   re-sort/refresh correctly; then change a single game's grouping-relevant field and confirm it
   moves between groups. The `startup-profile`-style timing on a large library (10k games, grouped)
   would confirm the O(updates×N)→O(updates) win.

## Axis assets (full investigation detail)
- `wayfinding/assets/database-gameupdated-lookup-axisA-items-mutation.md` — mutation-site census
- `wayfinding/assets/database-gameupdated-lookup-axisB-differ-invariants.md` — cost model + invariants
