# Installed distribution

The source tree is not the Playnite the user runs. Paths live in `AGENTS.local.md` (`Installed distribution`, `Deploy backup root`). Stop if that file or either path is missing. Do not invent a path.

An ordinary compile does not deploy. Deploy only when the task is to run a build on the installed distribution.

## Deploy

Compile with `build/build.ps1` (default x86). Its output directory is `build/<Configuration>` under the `build` folder. That script deletes the contents of `-OutputDir` before compiling, so `-OutputDir` is a build folder, never the installed distribution. A single project's `bin` folder is not a deploy source.

`build.ps1` looks for MSBuild in the default Visual Studio Community folder. If it isn't there, pass `-MSBuildPath` with the `MSBuild` path from `AGENTS.local.md`.

Every build of the Desktop or Fullscreen project runs `SETX PLAYNITE_SLN $(SolutionDir)`. That is a permanent user variable, which `ThemeFile.cs` reads to find the source tree. `build.ps1` in this repo leaves it pointing at this tree. When you build a copy of the tree, pass `/p:PostBuildEvent=` to MSBuild, or the variable ends up pointing at the copy.

Done when `Playnite.DesktopApp.exe` exists in that output and the output path is not the installed distribution.

Then:

1. Record which of `Playnite.DesktopApp` and `Playnite.FullscreenApp` are running from the installed distribution. Close every process whose image path is under that directory, including `Playnite.BrowserProcess` and `CefSharp.BrowserSubprocess`. Done when none remain.
2. Copy user data to `<Deploy backup root>\deploy\DeployBackup-<yyyy-MM-dd-HH-mm-ss>\`: `library/`, `config.json`, `fullscreenConfig.json`, `windowPositions.json`, `ExtensionsData/`, and `Common.config`. `library/` includes game media and can be large. The backup name stays `DeployBackup-*`. `PlayniteBackup-<date>.zip` in the backup root is Playnite's own rotating backup; a file with that name is eligible for deletion. Done when each of those paths exists in the timestamped folder.
3. Copy the build output onto the installed distribution. Leave every install file the build output does not contain. Skip `Common.config` and the other user-data paths in the list below. Inside `Extensions/` and `Themes/`, overwrite only folders the build output also contains. The build output has `Themes/` but no `Extensions/`, so nothing in the install's `Extensions/` changes. Done when `Playnite.DesktopApp.exe` matches the build output, `library/games.db` is unchanged, every extension folder that was there before is still present, and `Themes/Desktop/Default` matches the build output.
4. Confirm the install overlay in the next section. If the copy replaced `Common.config`, restore the overlay. Leave `source/Playnite/Common.config` as the devel file.
5. Start the modes recorded in step 1. Done when each recorded process is running from the installed distribution.

## User data

These stay in place across a deploy:

- `library/`
- `config.json`, `fullscreenConfig.json`, `windowPositions.json`
- `Backup/`, `backup.json`, `restoreBackup.json`
- `ExtensionsData/`, `ExtraMetadata/`
- `cache/`, `browsercache/`, `JITProfiles/`
- logs (`playnite.log`, `extensions.log`, `cef.log`, `debug.log`, and rotated logs)
- `Common.config` (the install overlay)

## Add-on browser

`source/Playnite/Common.config` is the devel file: `OfflineMode` true, services on localhost. Leave it that way.

The installed distribution's `Common.config` is the install overlay:

- `OfflineMode` = `False`
- `ServicesUrl` = `https://api.playnite.link/api/`
- `UpdateUrl` and `UpdateUrl2` stay on localhost
- `ThrowAllErrors` stays `True`
- `AppBranch` stays `devel`

`UpdateUrl` stays on localhost so a program-update check cannot replace this install with the official package. A failed check logs an error and a warning in `playnite.log`. Both are expected.

Done when the install file has those values and the committed devel file is unchanged.
