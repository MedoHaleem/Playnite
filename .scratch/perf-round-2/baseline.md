# Performance round 2: baseline

Status: done, the comparison is in `results.md`

Measured 2026-12-24 on commit `db70ca61` (release build, x86), before any change of this round.

- Library: a copy of the real one, 1,542 games, 1,490 visible in the grid.
- View: grid grouped by release year, Neon theme, maximized window on a 150% display.
- Add-ons, web browser, tray icon, registry and update checks are off. Their cost is not in these numbers.
- "median ms" is the time from the action until the UI thread is idle again. MB is what the whole process allocated, image loading included.
- The benchmark is in `bench/`, raw numbers are in `results/`. How to run it: `bench/run-bench.sh`.

## Startup (5 runs, disk cache warm)

```
operation                      n  median ms    max ms      MB  gen2
startup.1.process              5      129.7     130.7     0.0     0
startup.2.appCreated           5     1235.6    1236.9     0.0     0
startup.3.modelsCreated        5       57.9      60.8     0.0     0
startup.4.libraryOpened        5      729.5     764.4     0.0     0
startup.5.uiReady              5      643.7     649.8     0.0     0
startup.total                  5     2777.3    2834.6     0.0     0
```

## Whole app (2 runs)

```
operation                      n  median ms    max ms      MB  gen2
startup.1.process              2      128.6     129.1     0.0     0
startup.2.appCreated           2     1219.6    1221.4     0.0     0
startup.3.modelsCreated        2       59.6      59.6     0.0     0
startup.4.libraryOpened        2      674.0     681.5     0.0     0
startup.5.uiReady              2      600.3     621.0     0.0     0
startup.total                  2     2682.1    2709.0     0.0     0
info.window                    2 25748073.325748073.3     0.0     0
info.entries                   2     1490.0    1490.0     0.0     0
info.renderTier                2        2.0       2.0     0.0     0
grid.scroll.page              50      173.7     276.2    50.2    36
grid.scroll.step             120       22.6     107.8     6.6     9
grid.select                   24        1.8     305.9     0.1     0
grid.filter.a                  8      398.8     459.8    20.0     6
grid.filter.ass                8      133.3     162.4     4.7     2
grid.filter.assassin           8       48.0     177.1     3.0     0
grid.filter.(clear)            8      299.7     521.9    20.2     4
grid.group.Genre               8      377.9     656.5    21.9     5
grid.group.ReleaseYear         8      408.5     429.2    22.1     7
grid.sort.Playtime             8      420.9     439.2    21.7     6
grid.sort.Name                 8      424.2     436.4    21.7     6
grid.update.one               30        0.8      20.3     0.5     2
grid.update.200                4      119.7     137.5    98.0     0
panel.filter.open              6        2.5      63.7     0.1     0
panel.filter.close             6        2.1       2.3     0.1     0
panel.explorer.open            6        7.7      10.4     0.2     0
panel.explorer.close           6        2.4       2.6     0.1     0
switch.Details                 6      224.7     254.5     6.4     0
details.scroll.page           40       44.3     103.7    14.3     4
details.select                30       45.6     187.5     3.1     1
switch.List                    6      175.5     910.6    11.3     1
list.scroll.page              40       77.9     281.7     5.5     4
switch.Grid                    6      342.6     398.8    20.1     0
```

## Data only, no window (1 run)

```
operation                      n  median ms    max ms      MB  gen2
db.open                        4      216.2     513.4   204.3    11
info.games                     1     1542.0    1542.0     0.0     0
view.create.None               5       16.8      60.0     1.1     0
view.create.ReleaseYear        5       21.8      24.4     1.4     0
view.create.Genre              5       27.3      30.9     4.3     0
view.create.Tag                5      117.3     147.0    24.6     3
view.group.Genre               5       12.1      13.0     4.2     0
view.group.ReleaseYear         5        2.9       2.9     1.5     0
view.sort.Playtime             5        2.4       2.9     0.9     0
view.sort.LastActivity         5        2.5       6.8     0.9     0
view.sort.Genres               5        8.8       9.0     2.2     0
view.sort.Name                 5        2.4       2.5     0.9     0
filter.name.a                  5        2.3       3.7     1.1     0
filter.name.as                 5        1.4       1.4     0.8     0
filter.name.ass                5        1.4       3.9     0.7     0
filter.name.assa               5        1.3       1.5     0.7     0
filter.name.assassin           5        1.6       4.9     0.8     0
filter.name.(clear)            5        1.8       2.0     0.5     0
filter.installed.on            5        0.3       4.0     0.1     0
filter.installed.off           5        1.8       5.4     0.5     0
filter.genre.on                5        0.6       1.1     0.3     0
filter.genre.off               5        1.8       1.8     0.5     0
update.one                    20        0.5      20.5     0.5     0
update.200.oneByOne            3      100.7     104.6    91.8     0
update.200.buffered            3       94.1     114.7    91.8     0
update.200.changesGroup        3       92.0     100.7    91.8     0
filterPanel.data               5        6.7      22.7     1.1     0
explorer.data                  5        0.1       1.9     0.0     0
covers.decode.300              3     2505.8    2647.1   246.8     5
```
