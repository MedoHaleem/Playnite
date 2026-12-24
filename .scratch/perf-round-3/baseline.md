# Performance round 3: baseline

Status: done, plan in `plan.md`, comparison in `results.md`

Measured 2026-12-24 on commit `1c7f7ae3` (release build, x86), before any change of this round.

- Library: a copy of the real one, 1,542 games, 1,490 visible in the grid. Every run starts from the same database files.
- View: Glassnite theme (the one in use now), maximized window on a 150% display, hidden desktop. Rounds 1 and 2
  used the Neon theme, so their numbers can't be compared with these.
- Add-on code, web browser, tray icon, registry and update checks are off. Their cost is not in these numbers.
- "median ms" is the time from the action until the UI thread is idle again, "visible" until everything on the
  screen is ready. MB is what the whole process allocated.
- The benchmark is `../perf-round-2/bench/`, one part is measured with `run-part.sh`. New in this round:
  `browse.next` (holding the arrow key in the details view), `import.*`, `log.*`, `settings.save`, `search.*`, `menu.*`.

## Numbers

```
operation                      n  median ms    max ms      MB  gen2
db.open                        4      228.2     424.9   204.0    10
view.create.None               5        2.0      28.8     1.0     0
view.create.ReleaseYear        5        7.5       8.9     1.4     0
view.create.Genre              5       13.5      17.5     4.3     0
view.create.Tag                5       96.7     129.7    24.6     1
view.group.Genre               5       13.4      14.0     4.2     0
view.group.ReleaseYear         5        3.3       9.7     1.5     1
view.sort.Playtime             5        2.4      10.9     0.9     0
view.sort.LastActivity         5        2.5       7.6     0.9     0
view.sort.Genres               5       10.0      43.0     2.2     0
view.sort.Name                 5        2.5       3.3     0.9     0
filter.name.a                  5        2.3       8.3     1.1     0
filter.name.as                 5        1.4       1.6     0.8     0
filter.name.ass                5        1.3       5.7     0.7     0
filter.name.assa               5        1.4       1.6     0.8     0
filter.name.assassin           5        1.7       8.4     0.8     0
filter.name.(clear)            5        1.9       2.0     0.5     0
filter.installed.on            5        0.3       2.6     0.1     0
filter.installed.off           5        1.9       1.9     0.5     0
filter.genre.on                5        0.6       1.2     0.4     0
filter.genre.off               5        1.8       2.0     0.5     0
update.one                    20        0.6      20.9     0.5     0
update.200.oneByOne            3      106.4     115.1    91.7     0
update.200.buffered            3      100.0     109.2    91.8     0
update.200.changesGroup        3       98.8     106.9    91.9     0
filterPanel.data               5        6.6      24.5     1.1     0
covers.decode.300              3     2726.4    2814.7   247.2     7
import.nothingNew              8       25.9      53.4     4.7     0
import.200new                  6      472.4     612.2   154.1     1
remove.200                     6      260.4     385.0    72.4     0
log.200lines                  10       71.3      72.5     1.0     0
games.clone.500               10        0.6       2.8     0.8     0
settings.save                 10        9.9     187.3     0.1     0
startup.1.process             10      150.6     189.1     0.0     0
startup.2.appCreated          10      834.7    1074.6     0.0     0
startup.3.modelsCreated       10       92.6     131.8     0.0     0
startup.4.libraryOpened       10      711.2     818.4     0.0     0
startup.5.uiReady             10      430.3     461.5     0.0     0
startup.total                 10     2194.0    2671.3     0.0     0
visible:grid.scroll.page      25       11.6      40.2     0.0     0
grid.scroll.page              25       25.4     127.0    13.2     6
visible:grid.scroll.step      60        1.3       6.9     0.0     0
grid.scroll.step              60        2.1       8.1     0.1     0
visible:grid.select           12       39.9      57.5     0.0     0
grid.select                   12       41.2      58.3     4.8     2
visible:grid.filter.a          4       46.5      75.8     0.0     0
grid.filter.a                  4       66.8      96.6     5.8     0
visible:grid.filter.ass        4       42.5      64.5     0.0     0
grid.filter.ass                4       60.8      85.9     3.3     1
visible:grid.filter.assassin   4       17.8      27.9     0.0     0
grid.filter.assassin           4       30.1      44.9     2.5     0
visible:grid.filter.(clear)    4       35.9      53.6     0.0     0
grid.filter.(clear)            4       55.5      84.8     4.4     0
visible:grid.group.Genre       4       56.9      87.1     0.0     0
grid.group.Genre               4       83.7     127.6     8.0     0
visible:grid.group.ReleaseYear   4       41.1      66.3     0.0     0
grid.group.ReleaseYear         4       61.5      92.0     5.6     0
visible:grid.sort.Playtime     4       45.7      65.3     0.0     0
grid.sort.Playtime             4       61.1      91.2     5.0     0
visible:grid.sort.Name         4       57.4     131.9     0.0     0
grid.sort.Name                 4       79.8     170.5     5.1     1
visible:grid.scroll.afterSort   6       18.4      49.5     0.0     0
grid.scroll.afterSort          6       32.2      61.8    14.1     2
visible:grid.refresh.middle    1       47.1      47.1     0.0     0
grid.refresh.middle            1      103.8     103.8    12.5     0
visible:switch.Details         6       71.6     147.7     0.0     0
switch.Details                 6      123.9     446.9     9.2     2
visible:browse.next          240       47.2     254.0     0.0     0
browse.next                  240       55.9     391.6     6.2    25
visible:details.scroll.page   40        8.2      17.7     0.0     0
details.scroll.page           40       39.0     264.6     3.9     0
visible:details.select        30       42.3     424.3     0.0     0
details.select                30       50.5     448.1     5.3     7
visible:switch.List            6       78.1     253.5     0.0     0
switch.List                    6      118.3     256.7     8.7     0
visible:list.scroll.page      40        4.5      12.7     0.0     0
list.scroll.page              40       35.8     290.5     2.8     0
visible:switch.Grid            6       36.3      46.3     0.0     0
switch.Grid                    6       59.1      62.3     4.6     0
visible:grid.update.one       15        0.8      19.1     0.0     0
grid.update.one               15        0.9      19.2     0.5     0
visible:grid.update.200        2      104.0     107.5     0.0     0
grid.update.200                2      104.1     107.5    98.0     0
search.a                       6        2.0       2.2     1.0     0
search.wit                     6        1.4       1.6     0.8     0
search.assassin                6        1.6       1.9     0.8     0
search.the_legend_of_zelda     6        2.2       2.3     0.9     0
search.qzxv                    6        1.5       1.6     0.8     0
visible:menu.game.open        12       41.3      50.4     0.0     0
menu.game.open                12       41.9      55.7     1.2     0
visible:menu.game.close       12        0.4       0.8     0.0     0
menu.game.close               12        0.4       0.8     0.0     0
```

## Where the time goes (UI thread, sampling profiler)

| Operation | Biggest parts |
|---|---|
| Going through games (`browse.next`) | 35% loading images on the UI thread (cover, icon, images of the theme), 11% writing log lines |
| Importing new games | 50% writing log lines, 36% LiteDB |
| Startup | 26% parsing XAML of the theme and the app, 17% opening the database, 12% loading settings, 20% first layout |
| Scrolling and grouping | WPF building and recycling tiles, nothing of Playnite's own code above 6% |

One log line costs 0.33 ms because the file is opened and closed for each of them.

## Mistakes in the measurement, found and fixed

- Opening a game menu looked like it takes 340 ms. A bare WPF window without any Playnite code does the same on the
  hidden desktop: for the first 10 seconds every popup waits for the render thread. The menu is measured after that now
  and takes about 40 ms, nearly all of it in WPF.
- `settings.save` overwrote the window position, so later runs used a small window and were too fast. Each run starts
  with the same window position now, and the affected parts were measured again.
