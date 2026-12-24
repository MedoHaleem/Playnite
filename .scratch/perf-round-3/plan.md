# Performance round 3: plan

Status: done, not committed, not deployed

Baseline: [baseline.md](baseline.md). Numbers below are from the research on this PC (1,542 games, Glassnite theme),
"UI" = time the UI thread is blocked. Every change needs a test where one is possible, and the
benchmark has to show that nothing else got slower. Measured results: [results.md](results.md).

Rules for all changes: the library on disk is never at risk, add-on SDK and theme files keep working unchanged,
`AsyncImageLoading = false` stays synchronous, no new packages.

81 findings came out of the research (runtime, startup, database, WPF, pictures, fetching, view models, full screen and idle).
Two sceptics tried to refute each of them against the code. Their verdicts are part of the tables below.

## A. Data (done)

| # | Change | Measured problem |
|---|---|---|
| A1 | Library is read in the background while resources and theme load | `libraryOpened` 711 ms of the start |
| A2 | If the disk fails in the middle of a write, nothing else is written until the file is opened again. Saving several items in one transaction was the plan, but it is not safe, see the last four reviews | - |
| A3 | Import: find existing games in a dictionary, write each new game once, do not hold back updates while the add-on downloads | import of 200 games 472 ms (with A5): list searched for every game, new games written twice |
| A4 | Bulk edits (hide, favourite, status, removed tag, import exclusions...) cause one refresh | one refresh per game |
| A5 | Log files stay open | 0.33 ms per line, half of the import time |
| A6 | Sorting names of new games are filled off the UI thread | freeze after library update |

## B. Pictures (done)

| # | Change | Measured problem |
|---|---|---|
| B1 | Cover and icon of the selected game load in the background (desktop and full screen) | 8 ms median, 31 ms max on UI per selection |
| B2 | Missing files: no second lookup, one log line per file | 7.8 % of the UI time of a selection |
| B3 | Web pictures: one slow server does not block the others (still one download at a time per server), no half-written file when Playnite is closed during a download | one lock around all downloads |
| B4 | Search window uses cached list icons | 4-7 ms per keystroke |
| B5 | Menu icons from files are kept in memory | 2 % of the start |

## C. Start (done)

| # | Change | Expected |
|---|---|---|
| C1 | Parse theme XAML on worker threads, create the objects on the UI thread in the same order | -170 ms |
| C2 | Settings backup: copy of the files in the background, only if they changed | -65 ms |
| C3 | Logger, settings and theme list side by side | up to -115 ms |
| C4 | Jump list once, in the background, only if it changed | -130 ms with the default of 10 items, also on every game start |
| C5 | Add-on manifests read once per start | -50 ms |
| C6 | Repeated small lookups once (processes, font families) | -20 ms |
| C7 | A second instance that only passes on its arguments does not overwrite the JIT profile | keeps about -250 ms |

The expected values do not add up, because most of this now runs side by side.

## D. Fetching (done)

| # | Change | Expected |
|---|---|---|
| D1 | Emulator scan: file patterns parsed once | 3,329 -> 149 ms for the test folder |
| D2 | Install size scan: one directory listing per folder | 328 -> 158 ms |
| D3 | New games: size scan and metadata first, size scan of the rest of the library last | new games get covers sooner |
| D4 | Time limit also for asynchronous downloads: 30 s without any data from that server | no endless wait on a dead connection |
| D5 | Backup: already compressed pictures are stored, not compressed again | 3.3 -> 0.4 s per 150 MB |

## E. Idle and games (done)

| # | Change | Measured problem |
|---|---|---|
| E1 | Progress animations end with their window | UI thread kept drawing 60 times per second for minutes, also while a game runs |
| E2 | Dropped after the review: return from a game without `Thread.Sleep(1000)` on the UI thread | 1 s freeze while the window is still minimized |
| E3 | Known game process is checked directly instead of listing all processes every 2 s | 0.5 % of a core and 1 MB/s of garbage during a game |

## F. Rendering

| # | Change | Measured problem | State |
|---|---|---|---|
| F1 | Game lists reuse their item containers after a filter, sort or view change and when a group is scrolled away. Only for lists in recycling mode, never for a tile with a pressed mouse button | 1,148 tiles built where 50 are enough | done |
| F2 | Blurred background is drawn at a quarter (strong blur) or half of the resolution | GPU 23 % during every background change, 950 MB of video memory with the Default theme | done |
| F3 | Half a page of prepared rows instead of a full one in Details and List | UI work after every scroll step | dropped after the final benchmark: a page appears 6 ms later |

## Corrections after the sceptics

- Settings backup is replaced in one step (`File.Replace`). Delete and move could lose the old backup at exit.
- The time limit for downloads does not count the time in which the UI thread was too busy to report progress.
- Installed new games are measured before their metadata are downloaded, otherwise the store's size would be asked for and used.
- One game that can't be saved does not take the results of the size scan of others with it.
- Big add-on icons are not kept in memory.
- The blur is limited to 100 pixels by WPF. A smaller picture reaches that limit later, so a radius above 66 at 150 % scaling
  would have looked different. The research compared only radius 63. Fixed and covered by a test.

## Corrections after the first review

Four critics and four sceptics read the whole change and repeated the risky parts in experiments. What they found and what changed:

- **Damaged library after a disk error.** After a failed bulk save the items were saved one by one, on top of half-written pages.
  LiteDB repairs a file only when it is opened again. Now nothing is written after a disk error in the middle of a write, every later
  change fails with the original error. Playnite closes with its existing message about it at the next edit in the window;
  work in the background only writes it to the log.
- **Pictures lost if a bulk edit fails.** Old files are now deleted after the change is saved, not before.
- **Full screen start could hang** (about 1 in 10 with a custom theme): two parser threads ran static constructors of WPF controls
  that wait for each other. These 12 constructors now run on the UI thread first (4 ms). 0 of 130 full screen starts hung.
- **Crash in the grouped grid** when a filter hid one of two selected games: tiles created during the reset were treated as unused.
- **Pictures of the selected game:** the old cover stayed while an arrow key was held and pictures loaded slowly, and the cover
  blinked when an add-on needed more than 100 ms for a selection.
- **Return from a game (E2) is back to the old code.** Scripts and add-ons ran before the window came back and
  full screen mode lost the focus on the game.
- **Downloads:** many pictures from one slow server ran into the time limit while they waited for one of the two connections.
- Smaller ones: log files are free again 1-2 s after the last line, the JIT profile is recorded until the end again,
  system events are raised on the UI thread as before.

## Corrections after the second review

- **Bulk updates save every game separately again.** LiteDB has no copy of pages that become empty during a transaction, so it can't
  bring them back after a failure. With 200 games in one transaction a disk error or a killed process lost up to 90 of them. The first
  test missed it, because its games only got bigger. Now the result is the same as with commit `1c7f7ae3`: 106 to 119 simulated failures
  for each of four kinds of edits, at most one game lost, library empty in 10 of 119 (`1c7f7ae3`: 9 of 106) after an install size scan and in
  1 of 118 (1 of 109) after a removed tag.
- **Full disk:** nothing was saved until a restart, although LiteDB fails before it touches the file. Saving works again as soon as there is
  space, and an install size scan with a full disk does not stop the library update.
- **Keyboard focus in lists:** the search box, Tab and a return from another window gave the focus to a tile that showed a different game by then.
  Tiles that were selected or focused once are not used for other games any more.
- **Add-on controls in tiles** got `Loaded` twice without `Unloaded` in between when the list was scrolled and filtered in one step.
  A tile waits for its `Unloaded` now. In Details view with groups a few cases are left; the original has some there as well.
- Known limit: with an HTTP proxy, pictures with http:// addresses from many slow servers share two connections and can run into the time limit.

## Corrections after the third review

- **LiteDB's page cache is off again** (size 0, as in commit `1c7f7ae3`). If saving of a game fails because an unused page of the file can't be
  read, LiteDB keeps a page with half of the change in its cache and saves it together with the next game. That lost games, in a few cases the
  whole library. Without the cache none of 407 simulated failures did. The cache only saved 40 ms per 200 edited and 25 ms per 200
  imported games, so saving of existing games is as fast as before now.
- **Journal that can't be removed** after everything is saved is not an error any more, it only leaves the file too long until the next change.

## Corrections after the fourth review

- **Bulk removal removes every game separately again.** It is the same problem as with bulk updates, only with pages of the index: if both ends of it
  become empty in one interrupted transaction, neither LiteDB nor the repair in Playnite finds the games that should have stayed, and the library
  opens empty. The reviewers killed a real process during the removal: up to 6 % of the kills did that to a library with an unlucky layout. With
  the original loop it was none of 1,231. Removing 200 games takes as long as with commit `1c7f7ae3` again.

## Corrections after the fifth review

- **Bulk adding saves every item separately again**, so nothing is left of the bigger transactions. Collections that were migrated from Playnite 8
  or older are stored in the order of their ids. If the process was killed while 200 tags were added to such a collection, 22 of 2,715
  kills lost 62 to 249 of 300 existing tags. None of 1,831 did with commit `1c7f7ae3`. The gain was small: 200 games added in one call
  take 66 to 105 ms instead of 5 to 10 ms (`1c7f7ae3`: 75 to 128 ms), and the library import never used that call.
- **Proof that saving is the same as before:** the same 60 changes (add, update and remove, single and in bulk) were made in 306 random
  libraries with both builds. All reads, journals and page writes were identical, in the same order.
  `EveryItemHasOwnTransactionTest` fails if somebody puts more items into one transaction again.
- **Pictures:** a malformed web address of an icon or cover made the change of a game fail after it was saved. These addresses are ignored again, and
  problems with the cache of web backgrounds are only logged.
- Removing a list that contains an unknown game changes nothing, as before.

## Corrections after the sixth review and the final benchmark

The critic and the sceptic of the sixth round approved the change. Two things changed after it:

- **Sorting names:** they are filled in the background now, so the user can remove games at the same time. An update of a removed game was an
  unhandled error, now it is only logged (found and tested by the sceptic).
- **Half a page of prepared rows (F3) is out again.** Details and List view switch faster with it, but the first thing to see after a page
  down came later in every run (Details 8 -> 14 ms, List 5 -> 11 ms), and nothing is allowed to get slower. Both lists are as in commit
  `1c7f7ae3` again. The experiments of the reviewers with the real views were repeated after that, results in `results.md`.

## Found on the way, not caused by this work

- LiteDB repairs a file only if its header page was written before the failure, and it writes pages in no fixed order. A disk error or a
  killed process at the wrong moment of any save can leave an empty library. Writing the header first would close that gap, see the next section.
- `failCount = 0` in `GenericGameController.cs` is inside of the loop, so the limit of 5 failed checks is never reached and a game whose check keeps
  failing never counts as stopped. A fix changes when a game counts as stopped.
- A picture that the server cuts off early is still kept as complete.
- If saving of a game fails because of a read error and a new game is added right after that, LiteDB can lose one game (2 of 211 simulated
  failures with commit `1c7f7ae3`, 2 of 214 now).

## Not done without the user's decision

These go beyond a pure speed-up of this application or change a decision that was made on purpose, so they are proposals only.

| Idea | Why it is not a routine change | Who carries the risk |
|---|---|---|
| Update several libraries at the same time (28 -> about 16 s, 11 s if the slowest one starts first) | Add-ons were always called one after another, an add-on may rely on that | users of add-ons that are not thread safe |
| Several add-on update checks at once, higher connection limit | More load on the community server, and the limit applies to all add-ons | operator of the service, add-on authors |
| Start Chromium after the window (about -170 ms, -160 MB if never used) | An add-on that uses CefSharp directly could start it with wrong settings | users of such add-ons (login cookies) |
| Cache whole grid tiles as bitmaps instead of only the cover (render thread 9-11 -> 3 ms per frame) | `GameListItem_BitmapCache_AppliesToImageCoverOnlyWithoutClearType` records the decision against it: glows get clipped and text loses ClearType | everyone who shows names under covers or uses two monitors with different scaling |
| Own version of the grid's wrap panel | Playnite would maintain a fork of a third-party package | maintainer |
| New asynchronous picture source for themes | Extends the theme API | theme authors, maintainer |
| Write the header of LiteDB first in every save. Not a speed-up, but it closes the gap described above: library empty after 22 of 6,575 simulated failures while games were updated, 0 of 16,075 with the change. Bulk adding would be safe then, bulk updates and removals would not | Changes the order of writing for every save of every library | everyone, with their library |
| Pause WPF's animation clock while minimized | Needs reflection into WPF internals | everyone, after a Windows update |
| Controller and audio start on their own thread (-250 ms, full screen) | Can't be tested here without a controller | full screen users |

## Rejected (measured or read, not worth it)

- Refuted by a sceptic: skipping the selection when it is already the same. Scrolling to a game that is selected again depends on it.
- Parallel reading of the small library files, direct BSON reader: nothing the user waits for gets shorter any more, risk for the library.
- `IsAsync` bindings (default icon flashes), smaller decode sizes (not faster), larger picture cache (32-bit process),
  thumbnails on disk, loading the default theme only when needed (10 ms on top of C1).
- GC settings, NGEN, WPF's weak event switches, larger object heap threshold: measured, no visible gain.
- Toolhelp process snapshot (slower), shorter SDL start with hints (no gain), forced garbage collection when minimized, EcoQoS.
- Faster detection of a finished game: a launcher that hands over slowly would look like the end of the game.

## Small things that are left

Each is real but too small to see on its own: screen reader check lists processes three times (8 ms per window, only with UI Automation),
saving the library manager compares all items with each other (12 ms), known ROMs are searched linearly (0.3 s at 5,000 ROMs, in the background),
fixed pauses in library and add-on updates, pictures of one game are saved one after another, several `GetImage` calls for the same tile.
