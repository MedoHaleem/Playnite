# DesktopCollectionView: game-id index + set-based group updates

Status: done
Spec: `../PRD.md` (see "Desktop collection view section")
Blocked by: none

## What to build

Implement the "Desktop collection view section" decisions of the spec exactly. Behavior-preserving.

## Test seam

Seam 3 (new DesktopCollectionView test in Playnite.DesktopApp.Tests)

## Acceptance criteria

All Items mutation sites keep the index in sync; game update reaches every grouped entry; removal uses the index; DoGroupDbObjectsUpdate uses HashSet; Seam 3 scenarios in spec pass.
- Solution builds (command in spec Testing Decisions); relevant NUnit fixtures pass.

## Comments
- Added `Dictionary<Guid, List<GamesCollectionViewEntry>> entryIndex` in `DesktopCollectionView`, kept in sync at all `Items` mutation sites (`SetViewType` rebuild, `ClearItems`, `Database_GamesCollectionChanged` removal/addition, and `Dispose`).
- `Database_GameUpdated` looks up entries via `entryIndex` in O(1) and on the no-differ path calls `Items.OnItemMoved(existingItem, 0, 0)` on every grouped entry for that game (fixing the latent sibling re-sort bug).
- `Database_GamesCollectionChanged` removes entries using `entryIndex` instead of scanning `Items`.
- `DoGroupDbObjectsUpdate` builds a `HashSet<Guid>` of updated IDs and tests membership with `Overlaps`/`Contains`.
- Added `DesktopCollectionViewTests` in `Playnite.DesktopApp.Tests` covering Seam 3 scenarios (9 tests).
- Commit `f158ccbe`, merged `perf/ui-hotspots` in `cd481e8e`.
- Tests: `DesktopCollectionViewTests` 9/9 passed; `Playnite.DesktopApp.Tests` 20/20 passed; `Playnite.Tests` 288/291 passed (3 pre-existing environment failures in `DateTimesTests.FutureDatesAreNotWeekdays` and `ProcessStarterTests`).
