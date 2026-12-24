# Extra Metadata Loader: ask Steam for trailers in the background

Extra Metadata Loader 1.87 asked Steam on the UI thread whether a trailer exists, every time a game was selected.
That froze the window for 0.3-0.7 s, once for more than 5 s. `async-trailer.patch` moves it to the background.

- Based on commit 0d5e7e1 of the branch `emlCrashFix2025` in darklinkpower/PlayniteExtensionsCollection (MIT), the source of version 1.87.
- An answer for a game that isn't selected any more is ignored.
- No connection to Steam no longer deletes the saved `*_SteamAppDetails.json` file.

`build.sh <empty folder> <Playnite folder>` fetches that commit, applies the patch and builds against the libraries of the installed Playnite.
Copy the resulting `ExtraMetadataLoader.dll` and `.pdb` into the add-on's folder while Playnite is closed.
Build it again when Playnite gets a different Magick.NET version, the add-on uses Playnite's copy for editing logos.
Keep a copy of the original add-on folder, copying it back undoes the change.
An update of the add-on replaces them. Check then whether the new version still waits for Steam before patching it.

Measured on 2026-12-24 in the installed Playnite with games never opened before: the freeze after selecting one went from
398 ms (16 games) to 36 ms (10 games), medians without the first 150 ms. Those first 150 ms contain about 55 ms for the
selection itself, which this change doesn't touch.

Not tested: switching between trailer and microtrailer, because no game here has a microtrailer.
