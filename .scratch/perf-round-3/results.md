# Performance round 3: results

Status: done, deployed 2026-12-24

Compared 2026-12-24: commit `1c7f7ae3` (before) and the working tree (after), both release builds, x86. Same benchmark, same copy of the
library (1,542 games) and same settings as in [baseline.md](baseline.md). Both builds were measured in turns. What was changed and why is in [plan.md](plan.md).

## Summary (median)

| | Before | After |
|---|---|---|
| Start until the library is ready | 1.92 s | 1.48 s |
| Import 200 new games | 495 ms | 88 ms |
| Library update without new games | 18 ms | 2 ms |
| Remove 200 games | 351 ms | 74 ms |
| Clear the filter in the grid | 48 ms | 21 ms |
| Sort the grid by playtime | 58 ms | 29 ms |
| Next game while an arrow key is held (Details view) | 46 ms | 28 ms |
| Switch to Details view | 80 ms | 37 ms |
| Search for emulators, 3,000 files | 3.0 s | 0.24 s |
| Install size on disk, 3,000 files | 300 ms | 165 ms |
| Backup of 136 MB of pictures | 3.1 s | 0.8 s |

The last three are not part of the benchmark. They were measured with the finished code of both builds and a made-up folder (pictures: a part of the
library), median of 5, two quiet rounds. The plan has numbers from prototypes, backup gains less than expected there (0.8 instead of 0.4 s).

## Not faster, on purpose

- **Saving is the same as before.** Several items in one transaction, for adding, updating and removing, and a small page cache were tried and taken
  out again, because the reviews showed that a killed process or a disk error can then lose more games than before, up to the whole library.
  Importing and removing are faster because of cheap log lines and a faster search for known games.
- **Scrolling** is the same. Half a page of prepared rows was taken out, a page appeared 6 ms later with it.

## How to read the numbers

- "visible" is the time until everything on the screen is ready. The line without it includes tiles and rows outside of the screen.
- 22 starts and 4 runs of every other part per build, raw numbers are in `results/final/`. The part `switch` (Details, List, `browse.next`) was measured
  again after the last change to both lists, everything else before it. That change doesn't touch the other parts.
- `startup.5.uiReady` got longer because work that was waited for earlier ends there now. Only `startup.total` counts.
- `settings.save` looks slower (1.7 -> 4.2 ms) because of the order in the benchmark. Measured on its own both builds take about 4.1 ms, its code is unchanged.
- `panel.*.open`, `grid.update.*`, `view.sort.Genres` and `details.scroll.page`: the difference comes from single runs and is there in both builds.
- `remove.200` before: 131 to 429 ms, it varies a lot. After: 67 to 98 ms.
- Not in the numbers: code of add-ons, web browser, tray icon, update checks and full screen mode.

```
operation                          n  before ms  after ms  change  MB before  MB after
db.open                       16/16       242.2     181.9    -25%      204.0     202.8
view.create.None              20/20         1.9       2.1     +6%        1.0       1.0
view.create.ReleaseYear       20/20         5.7       5.7     +0%        1.4       1.4
view.create.Genre             20/20        12.1      12.0     -1%        4.3       4.3
view.create.Tag               20/20        96.6      91.8     -5%       24.6      24.6
view.group.Genre              20/20        12.6      12.6     +0%        4.2       4.2
view.group.ReleaseYear        20/20         3.0       3.0     -1%        1.5       1.5
view.sort.Playtime            20/20         2.4       2.4     +0%        0.9       0.9
view.sort.LastActivity        20/20         2.5       2.5     -1%        0.9       0.9
view.sort.Genres              20/20         7.7       8.8    +13%        2.2       2.2
view.sort.Name                20/20         2.6       2.5     -3%        0.9       0.9
filter.name.a                 20/20         2.4       2.3     -1%        1.1       1.1
filter.name.as                20/20         1.5       1.4     -4%        0.8       0.8
filter.name.ass               20/20         1.4       1.3     -5%        0.7       0.7
filter.name.assa              20/20         1.4       1.5     +4%        0.7       0.8
filter.name.assassin          20/20         1.6       1.7     +4%        0.8       0.8
filter.name.(clear)           20/20         1.9       1.8     -4%        0.5       0.5
filter.installed.on           20/20         0.4       0.3     -6%        0.1       0.1
filter.installed.off          20/20         1.9       1.9     +1%        0.5       0.5
filter.genre.on               20/20         0.6       0.6     +0%        0.3       0.3
filter.genre.off              20/20         1.8       1.8     -2%        0.5       0.5
update.one                    80/80         0.5       0.5     -4%        0.5       0.5
update.200.oneByOne           12/12       105.6     103.5     -2%       91.7      91.7
update.200.buffered           12/12        99.6      98.5     -1%       91.8      91.8
update.200.changesGroup       12/12        98.0      96.7     -1%       91.9      91.9
filterPanel.data              20/20         7.4       6.6    -11%        1.1       1.1
explorer.data                 20/20         0.1       0.1    -18%        0.0       0.0
covers.decode.300             12/12      2700.3    2674.3     -1%      247.1     247.1
import.nothingNew             16/16        17.6       2.1    -88%        4.7       0.5
import.200new                 12/12       495.4      88.2    -82%      152.8      56.6
remove.200                    12/12       350.8      74.0    -79%       71.6      71.2
log.200lines                  20/20        72.6       1.1    -98%        1.0       0.1
games.clone.500               20/20         0.6       0.6     +5%        0.8       0.8
settings.save                 20/20         1.7       4.2   +141%        0.1       0.1
startup.1.process             22/22       126.6     122.7     -3%        0.0       0.0
startup.2.appCreated          22/22       786.1     614.0    -22%        0.0       0.0
startup.3.modelsCreated       22/22        87.4      47.6    -46%        0.0       0.0
startup.4.libraryOpened       22/22       607.3     282.1    -54%        0.0       0.0
startup.5.uiReady             22/22       317.8     385.0    +21%        0.0       0.0
startup.total                 22/22      1923.0    1480.6    -23%        0.0       0.0
visible:grid.scroll.page     100/100       11.2      11.2     -1%        0.0       0.0
grid.scroll.page             100/100       24.5      24.1     -2%       11.6      11.0
visible:grid.scroll.step     240/240        1.4       1.3     -5%        0.0       0.0
grid.scroll.step             240/240        2.4       2.3     -7%        0.1       0.1
visible:grid.select           48/48        34.2      23.9    -30%        0.0       0.0
grid.select                   48/48        35.2      25.5    -28%        4.8       5.0
visible:grid.filter.a         16/16        49.1      37.1    -24%        0.0       0.0
grid.filter.a                 16/16        68.5      42.2    -38%        5.8       3.4
visible:grid.filter.ass       16/16        31.3      22.2    -29%        0.0       0.0
grid.filter.ass               16/16        43.9      28.6    -35%        3.3       2.1
visible:grid.filter.assassin  16/16        17.6      12.4    -29%        0.0       0.0
grid.filter.assassin          16/16        29.1      20.1    -31%        2.5       1.8
visible:grid.filter.(clear)   16/16        31.9      15.1    -53%        0.0       0.0
grid.filter.(clear)           16/16        47.8      20.6    -57%        4.4       1.4
visible:grid.group.Genre      16/16        54.4      35.8    -34%        0.0       0.0
grid.group.Genre              16/16        74.3      41.1    -45%        8.0       5.3
visible:grid.group.ReleaseYear  16/16        36.6      25.2    -31%        0.0       0.0
grid.group.ReleaseYear        16/16        55.9      30.6    -45%        5.6       2.6
visible:grid.sort.Playtime    16/16        41.0      21.8    -47%        0.0       0.0
grid.sort.Playtime            16/16        58.3      28.5    -51%        5.0       2.0
visible:grid.sort.Name        16/16        42.4      23.9    -44%        0.0       0.0
grid.sort.Name                16/16        61.0      30.6    -50%        5.0       2.0
visible:grid.scroll.afterSort  24/24        23.6      19.2    -19%        0.0       0.0
grid.scroll.afterSort         24/24        32.5      28.4    -13%       14.7      13.7
visible:grid.refresh.middle    4/4         33.9      24.1    -29%        0.0       0.0
grid.refresh.middle            4/4         81.5      49.4    -39%       36.7      19.4
visible:switch.Details        12/12        80.2      37.1    -54%        0.0       0.0
switch.Details                12/12       142.9      55.0    -61%        9.2       2.3
visible:browse.next          480/480       45.6      27.6    -39%        0.0       0.0
browse.next                  480/480       53.6      37.0    -31%        6.3       5.8
visible:details.scroll.page   80/80         9.0       8.6     -4%        0.0       0.0
details.scroll.page           80/80        39.3      45.6    +16%        4.2       4.0
visible:details.select        60/60        44.3      31.7    -29%        0.0       0.0
details.select                60/60        53.4      43.7    -18%        5.3       4.9
visible:switch.List           12/12       102.3      79.9    -22%        0.0       0.0
switch.List                   12/12       142.6     120.4    -16%        8.8       8.7
visible:list.scroll.page      80/80         4.8       4.9     +4%        0.0       0.0
list.scroll.page              80/80        43.3      43.3     +0%        2.8       2.8
visible:switch.Grid           12/12        37.6      25.1    -33%        0.0       0.0
switch.Grid                   12/12        63.9      32.1    -50%        4.5       1.5
visible:grid.update.one       60/60         0.8       1.0    +17%        0.0       0.0
grid.update.one               60/60         0.9       1.0    +18%        0.5       0.5
visible:grid.update.200        8/8        108.7     120.8    +11%        0.0       0.0
grid.update.200                8/8        108.7     120.8    +11%       98.0      97.8
search.a                      24/24         2.1       2.1     -0%        1.0       1.0
search.wit                    24/24         1.5       1.5     +2%        0.8       0.8
search.assassin               24/24         1.8       1.8     +1%        0.8       0.8
search.the_legend_of_zelda    24/24         2.3       2.4     +4%        0.9       0.9
search.qzxv                   24/24         1.5       1.5     -2%        0.8       0.8
visible:menu.game.open        48/48        37.2      34.5     -7%        0.0       0.0
menu.game.open                48/48        38.2      35.1     -8%        1.2       1.2
visible:menu.game.close       48/48         0.4       0.4     -3%        0.0       0.0
menu.game.close               48/48         0.4       0.4     -4%        0.0       0.0
visible:panel.filter.open     12/12         4.9       6.3    +28%        0.0       0.0
panel.filter.open             12/12         5.4       8.7    +63%        0.2       0.2
visible:panel.filter.close    12/12         5.3       5.3     -1%        0.0       0.0
panel.filter.close            12/12         6.3       6.2     -1%        0.3       0.3
visible:panel.explorer.open   12/12         5.7       7.4    +30%        0.0       0.0
panel.explorer.open           12/12         6.8       9.0    +32%        0.3       0.3
visible:panel.explorer.close  12/12         6.0       5.5     -9%        0.0       0.0
panel.explorer.close          12/12         7.2       6.4    -11%        0.3       0.3
```

## Checks

- All tests pass except the three that fail on this PC without any change (`FutureDatesAreNotWeekdays`, `ShellExecuteTest`, `StartProcessWaitTest`).
- Five pictures of the window: 0 pixels different. Theme resources (Default desktop and full screen, Glassnite): 0 errors.
- Storage: 60 random changes in each of 306 libraries, all reads, journals and page writes identical to commit `1c7f7ae3`.
- Lists: search, dialogs, mouse, menus and played games behave the same, tiles are loaded and unloaded equally often. The grid builds 180 tiles
  instead of 1,593 in 12 filter changes.
- Six review rounds with a critic and a sceptic each, the last one approved by both. After it: the small fix for sorting names that the sceptic had
  tested, and both lists back to the original number of prepared rows.
- Installed distribution: starts with all 25 add-ons that are switched on, no new errors in its logs. That first start took 3.2 s, earlier ones about
  3.1 s. The first start after a deploy has no JIT profile, so the real gain with add-ons has to be read from later starts.
- Not checked: full screen mode of the installed distribution, a controller, a real game.
