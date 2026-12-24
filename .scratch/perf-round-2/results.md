# Performance round 2: results

Status: done, deployed, not committed

Compared 2026-12-24: commit `db70ca61` (before) and the working tree (after), both release builds, x86.
Same benchmark, same copy of the library, same settings as in `baseline.md`. The one difference is that the
translation files of the 18 installed add-ons that have one are loaded now too, in both builds, because they
make resource lookups slower. Add-on code still doesn't run.

"visible" is the time until everything on the screen is ready. The line without it also includes tiles
outside of the screen.

5 starts, 2 runs of the whole app each. Median ms, raw numbers are in `results/final/`.

```
operation                          n  before ms  after ms  change  MB before  MB after
startup.1.process              7/7        131.2     130.5     -0%        0.0       0.0
startup.2.appCreated           7/7       1333.3     759.1    -43%        0.0       0.0
startup.3.modelsCreated        7/7        110.3      83.2    -25%        0.0       0.0
startup.4.libraryOpened        7/7        658.0     640.8     -3%        0.0       0.0
startup.5.uiReady              7/7        574.5     351.2    -39%        0.0       0.0
startup.total                  7/7       2826.6    1955.8    -31%        0.0       0.0
visible:grid.scroll.page      50/50         9.9       5.7    -43%        0.0       0.0
grid.scroll.page              50/50       166.1      87.2    -48%       50.6      30.7
visible:grid.scroll.step     120/120        0.7       0.7     -2%        0.0       0.0
grid.scroll.step             120/120       23.0      13.0    -43%        7.0       4.3
grid.select                   24/24         1.8       1.7     -3%        0.1       0.1
visible:grid.filter.a          8/8        338.3     151.4    -55%        0.0       0.0
grid.filter.a                  8/8        371.9     230.0    -38%       28.7      20.0
visible:grid.filter.ass        8/8        122.7      46.8    -62%        0.0       0.0
grid.filter.ass                8/8        138.9      67.6    -51%        4.7       4.4
visible:grid.filter.assassin   8/8         38.5      24.5    -36%        0.0       0.0
grid.filter.assassin           8/8         49.6      31.1    -37%        3.0       3.0
visible:grid.filter.(clear)    8/8        317.8      97.7    -69%        0.0       0.0
grid.filter.(clear)            8/8        323.1     165.2    -49%       20.3      15.2
visible:grid.group.Genre       8/8        390.2     142.9    -63%        0.0       0.0
grid.group.Genre               8/8        392.8     246.5    -37%       22.0      21.5
visible:grid.group.ReleaseYear   8/8        412.4     131.3    -68%        0.0       0.0
grid.group.ReleaseYear         8/8        418.6     202.1    -52%       22.3      17.1
visible:grid.sort.Playtime     8/8        426.8     122.5    -71%        0.0       0.0
grid.sort.Playtime             8/8        433.2     202.0    -53%       21.9      16.4
visible:grid.sort.Name         8/8        382.4     124.9    -67%        0.0       0.0
grid.sort.Name                 8/8        386.0     192.4    -50%       21.5      16.3
visible:grid.scroll.afterSort  12/12        50.9      16.2    -68%        0.0       0.0
grid.scroll.afterSort         12/12       172.4     113.8    -34%        8.6      22.8
visible:grid.refresh.middle    2/2        134.0      74.8    -44%        0.0       0.0
grid.refresh.middle            2/2        210.6     137.2    -35%       27.2      28.2
grid.update.one               30/30         0.9       0.9     +1%        0.5       0.5
grid.update.200                4/4        115.3     143.9    +25%       97.9      97.9
panel.filter.open              6/6          2.3       2.5     +6%        0.1       0.1
panel.filter.close             6/6          2.2       2.3     +1%        0.1       0.1
panel.explorer.open            6/6          5.0       4.5    -11%        0.2       0.2
panel.explorer.close           6/6          2.3       2.4     +6%        0.1       0.1
visible:switch.Details         6/6        157.7      69.1    -56%        0.0       0.0
switch.Details                 6/6        182.1      85.9    -53%        6.4       5.9
visible:details.scroll.page   40/40         5.3       3.0    -43%        0.0       0.0
details.scroll.page           40/40        43.2      32.2    -25%       14.2      14.3
details.select                30/30        29.2      31.4     +8%        2.9       2.9
visible:switch.List            6/6         94.6      77.7    -18%        0.0       0.0
switch.List                    6/6        162.1     132.0    -19%       11.3      11.2
visible:list.scroll.page      40/40         9.2       5.1    -45%        0.0       0.0
list.scroll.page              40/40        74.1      56.2    -24%        5.5       5.5
visible:switch.Grid            6/6        295.6     101.4    -66%        0.0       0.0
switch.Grid                    6/6        298.5     166.6    -44%       20.1      15.2
```

- `grid.update.200` is noise: the slow samples are those where a full garbage collection happened, in both
  builds. Measured again with both builds taking turns: 100 to 107 ms before, 98 to 112 ms after.
- With the default theme: startup 1,891 to 1,536 ms, sorting 131 to 55 ms until it's visible (1 run each).
- Database, filter and sort code on its own didn't change and takes the same time.

## What changed

1. **Resource index** (`source/Playnite/ResourceIndex.cs`). WPF asked up to 189 dictionaries for every
   resource, most of the time for something that isn't in any of them. Half of the time spent on scrolling
   went there. Now one dictionary knows where everything is.
2. **Add-on translations share one dictionary** (`Localization.cs`). Same reason. Each file is also parsed
   once and not twice.
3. **Theme is loaded once** (`Themes.cs`). Every theme file was parsed twice, the first time only to find
   out if it works. Now a broken theme puts the original resources back.
4. **Command pipe starts in the background** (`PipeServer.cs`, `PlayniteApplication.cs`).
5. **Graphics card query only when needed** (`PlayniteSettings.cs`). It only provides the default for
   "animate background transitions", but it ran on every start.
6. **Grid builds visible tiles first** (`LibraryGridView.cs`), after filtering, sorting, grouping and
   switching to it. This also gets rid of 34 to 156 tiles that WPF built and never showed.

## How it was checked

- Pictures of the window (Neon theme) are the same pixel by pixel: start, filtered, grouped by genre, sorted by
  playtime, refreshed while scrolled to the middle.
- `bench/check-resources.sh`: every resource (1,377 to 1,693 keys) resolves to the same content with and
  without the index, in Fullscreen mode, in the default desktop theme and in the 4 installed themes. The
  only difference are 1 to 3 styles that WPF seals a moment later. Without the index about 100 others are
  in the same state.
- The same pictures with the default theme.
- All test projects: 396 tests, 393 pass. The 3 failures (`FutureDatesAreNotWeekdays`, `ShellExecuteTest`,
  `StartProcessWaitTest`) are the same as before this round.
- New tests: index, theme loading and going back from a broken theme, add-on translations, pipe server,
  graphics card default, order of building tiles.

- Deployed on 2026-12-24 and started 3 times with all 20 add-ons: no warning or error that wasn't in the logs
  before. Seconds from the first log line to "Application started":

  | | Before | After |
  |---|---|---|
  | First start after a deploy | 4.94 | 3.32 |
  | Later starts | 3.31, 3.34 | 3.18, 2.70 |

  These are single starts, so only a rough indication. Add-on loading is a big part of them.

Not checked: Fullscreen mode on a screen.

## Mistakes caught on the way

- `compare-pictures.py` compared every picture with itself (path separators), so its first "no difference"
  results were worthless. It's fixed, has been tried on two different pictures, and everything was compared again.
- The index froze brushes and sealed styles at first. An add-on that changes a color in resources would
  have crashed.
- A broken theme file stayed locked after the failed load. It's released now, a test covers it.

## Behavior to know about

Theme dictionaries are no longer listed in `Application.Current.Resources.MergedDictionaries`. Resources are
found as before, but an add-on that searches that list for a theme *file* won't find it. None of the add-ons
installed here depends on it (checked in their code). PlayniteAchievements goes through the list, but asks
each dictionary for a key, which works with the index, and finds the theme folder by its ID.

## Left alone

- **Reading the library files in parallel** (about 100 ms of startup). LiteDB has shared caches that are not
  safe for that. Playnite takes a read error for a damaged library and rewrites the file.
- **Main menu is built twice during startup** (about 40 ms). Doing it later could affect how the menu opens.
- **Loading add-ons** (about 1.35 s of a real start according to the log). That is code of the add-ons.
- What remains of scrolling and grouping is WPF building tiles, no single part of it is above 2.5%.
