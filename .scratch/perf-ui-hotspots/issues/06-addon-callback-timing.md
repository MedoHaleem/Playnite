# ExtensionFactory: warn on slow add-on/script callbacks

Status: done
Spec: `../PRD.md` (see "Add-on callback timing section")
Blocked by: none

## What to build

Implement the "Add-on callback timing section" decisions of the spec exactly. Behavior-preserving.

## Test seam

None (log side effect) - build + manual

## Acceptance criteria

Every per-script/per-plugin invocation in the listed fan-outs is timed; warning names add-on, event, ms; thresholds 50ms (game selected) / 500ms (others); exception handling and order unchanged; existing ExecutionTimer usages unchanged.
- Solution builds (command in spec Testing Decisions); relevant NUnit fixtures pass.

## Comments

- Done on branch perf/06-addon-callback-timing (commit c2bac9d6, merged perf/ui-hotspots in e98bd742).
- Added `SlowCallbackTimer` (IDisposable, in source/Playnite/Common/Timer.cs) next to `ExecutionTimer`, which is unchanged. It warns `Slow add-on callback: <name> script|plugin took N ms to handle <Event> (threshold T ms)`.
- In ExtensionFactory, each of the 22 per-script/per-plugin calls in the 11 listed fan-outs now runs inside `using (new SlowCallbackTimer(...))` inside the existing try. Catch blocks, order and the OnGameStarting CancelStartup early return are unchanged. Thresholds are constants: 50 ms for OnGameSelected, 500 ms for the others.
- No unit test seam (log side effect). Solution builds. Playnite.DesktopApp.Tests: 11/11 pass. Playnite.Tests: 282/285 pass. The 3 failures (DateTimesTests.FutureDatesAreNotWeekdays (locale), ProcessStarterTests.ShellExecuteTest/StartProcessWaitTest) are environment-dependent and in code this ticket doesn't touch.
- Manual smoke check (human): a script/plugin that sleeps in OnGameSelected should log a warning in playnite.log.
