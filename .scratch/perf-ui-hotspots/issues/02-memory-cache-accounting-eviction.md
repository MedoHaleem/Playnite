# MemoryCache: correct size accounting + batch eviction to low-water mark

Status: done
Spec: `../PRD.md` (see "Image memory cache section")
Blocked by: none

## What to build

Implement the "Image memory cache section" decisions of the spec exactly. Behavior-preserving.

## Test seam

Seam 2 (new MemoryCacheTests)

## Acceptance criteria

Duplicate TryAdd leaves size unchanged; eviction reaches <= 85% of limit and keeps recently-accessed items; Clear zeroes size with no GC.Collect; oversize item rejected; public API signatures unchanged (plus read-only current-size property).
- Solution builds (command in spec Testing Decisions); relevant NUnit fixtures pass.

## Comments

Done in commit e53f9cb1 (branch perf/02-memory-cache-accounting-eviction, already up to date with perf/ui-hotspots).
- `MemoryCache`: size changes only when `TryAdd`/`TryRemove` actually succeeds. Eviction runs under a lock, orders by a monotonic access stamp (`DateTime.Now` is too coarse to tell accesses apart), keeps the just-added item, and removes items until size <= 85% of the limit. `Clear` removes items one by one (exact accounting) and no longer calls `GC.Collect`. Added a read-only `CurrentSize` property. Existing signatures are unchanged; `CacheItem` gained only internal members.
- New `MemoryCacheTests` (5 tests): size after add/remove, duplicate add, eviction to the low-water mark with recency kept, Clear, and the oversize item. Red on the old code, green now.
- Full suites: Playnite.Tests 287/290. The 3 failures (DateTimesTests.FutureDatesAreNotWeekdays, ProcessStarterTests x2) also fail on the base build. Playnite.DesktopApp.Tests 11/11.
