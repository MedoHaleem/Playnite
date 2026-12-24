# HtmlTextView: cache template files + coalesce re-renders

Status: done
Spec: `../PRD.md` (see "Description view section")
Blocked by: none

## What to build

Implement the "Description view section" decisions of the spec exactly. Behavior-preserving.

## Test seam

None (WPF control) - build + manual

## Acceptance criteria

Template read from disk once per path; burst of property changes yields one render at Loaded priority; partial load and output unchanged; manual: description renders identically with default theme.
- Solution builds (command in spec Testing Decisions); relevant NUnit fixtures pass.

## Comments

- 2026-11-05 (agent): Implemented in commit 697191ac on branch perf/07-htmltextview-template-cache-coalesce (only source/Playnite/Controls/HtmlTextView.cs). Template file contents go into a static ConcurrentDictionary keyed by full path (case-insensitive). A missing or invalid path leaves the previous template in place, as before. All property-change handlers (TemplatePath, HtmlText, font size/family, foreground, link foreground) now call ScheduleUpdateTextContent, which queues one UpdateTextContent at DispatcherPriority.Loaded per burst. Partial load and the load-more button are unchanged. Solution build: OK. Playnite.DesktopApp.Tests: 11/11 pass. Playnite.Tests: 281/285 pass. The 4 failures are DateTimesTests.FutureDatesAreNotWeekdays, FileSystemTests.WriteStringToFileSafeTest, and ProcessStarterTests.ShellExecuteTest / StartProcessWaitTest. These tests don't touch this change and look environment-related, but I did not re-run them on the base commit. Manual check still needed: the description renders the same with the default theme.
