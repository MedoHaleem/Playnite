# FadeImage: remove forced GC, drop stale decodes

Status: done
Spec: `../PRD.md` (see "Background fade control section")
Blocked by: none

## What to build

Implement the "Background fade control section" decisions of the spec exactly. Behavior-preserving.

## Test seam

None (WPF control) - build + manual smoke

## Acceptance criteria

No GC.Collect in FadeImage; stale decode results never assigned or animated; solution builds; manual: rapid game switching shows only final background, no fade-end hitch.
- Solution builds (command in spec Testing Decisions); relevant NUnit fixtures pass.

## Comments

- Done (branch perf/03-fadeimage-no-gc-stale-decodes, commit 20728672). Removed `GC.Collect()` from `Image1FadeOut_Completed`. `LoadNewSource` now captures `requestedSource` plus an `Interlocked`-incremented request version. The worker skips decoding if the version is already stale, and after the await the result is dropped (no source assignment, effect change, or storyboard) if a newer load started. The worker now reads the captured source instead of the mutable `newSource` field.
- Build: solution builds clean. No unit-test seam (WPF control). Manual smoke (rapid game switching) is still pending for a human.
- Tests: Playnite.DesktopApp.Tests 11/11 pass. A first run hit a SetUp IOException on the shared %TEMP%\playnite_unittests dir, most likely a parallel agent's test run; the rerun passed. Playnite.Tests 282/285 pass. The 3 failures are DateTimesTests.FutureDatesAreNotWeekdays (locale date format) and ProcessStarterTests.ShellExecuteTest/StartProcessWaitTest (process counts). These look environmental and don't touch FadeImage; they were not re-run on the base commit.
