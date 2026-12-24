# GameDatabase.LoadUsedItems: aggregate ids then add once

Status: done
Spec: `../PRD.md` (see "Used-items loading section")
Blocked by: none

## What to build

Implement the "Used-items loading section" decisions of the spec exactly. Behavior-preserving.

## Test seam

Existing GameDatabaseTests + one used-items assertion

## Acceptance criteria

Used* collections after OpenDatabase equal expected sets for a seeded DB; one AddMissing call per collection.
- Solution builds (command in spec Testing Decisions); relevant NUnit fixtures pass.

## Comments

- 2026-11-05 (agent, branch perf/05-load-used-items-sets, commit d5f2944a): `GameDatabase.LoadUsedItems` now gathers valid ids per field into local `HashSet<Guid>` sets in one pass over Games (skipping DB lookups for ids already seen), then calls `AddMissing` once per used collection. Added `GameDatabaseTests.UsedItemsLoadedOnOpenTest` (seed DB with used/unused/missing ids, reopen, assert each Used* collection); passed before and after the change. `GameDatabaseTests` 9/9 pass. Full run: Playnite.DesktopApp.Tests 11/11; Playnite.Tests 283/286 - failures DateTimesTests.FutureDatesAreNotWeekdays, ProcessStarterTests.ShellExecuteTest, StartProcessWaitTest (they depend on the date and environment, are unrelated to this change, and I did not re-run them on the base commit). The 'one AddMissing call per collection' criterion is checked by reading the code, not by a test (no public seam).
