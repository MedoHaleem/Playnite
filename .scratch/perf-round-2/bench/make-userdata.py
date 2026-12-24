"""Creates bench settings from a real config.json: same look and view, nothing that reaches outside the bench folder.
usage: make-userdata.py <real playnite folder> <userdata folder> <library copy>"""
import json, os, shutil, sys
src, dst, lib = sys.argv[1:4]
c = json.load(open(os.path.join(src, 'config.json'), encoding='utf-8-sig'))
keep = {k: v for k, v in c.items() if isinstance(v, (bool, int, float)) or k in ('ViewSettings', 'Theme', 'FontFamilyName', 'MonospaceFontFamilyName', 'Language', 'DetailsVisibility')}
keep.update(DatabasePath=lib, AutoBackupEnabled=False, EnableTray=False, StartOnBoot=False, CheckForLibraryUpdates=0, CheckForEmulatedLibraryUpdates=0,
            CheckForProgramUpdates=3, CheckForAddonUpdates=3, ShowNahimicServiceWarning=False, QuickLaunchItems=0, FirstTimeWizardComplete=True,
            DiscordPresenceEnabled=False, EnableGameControllerSupport=False, TraceLogEnabled=False, SystemSearchHotkey=None)
os.makedirs(dst, exist_ok=True)
json.dump(keep, open(os.path.join(dst, 'config.json'), 'w'), indent=1)
wp = os.path.join(src, 'windowPositions.json')
if os.path.exists(wp): shutil.copy(wp, dst)
theme = os.path.join(src, 'Themes', 'Desktop', c['Theme'])
if os.path.isdir(theme): shutil.copytree(theme, os.path.join(dst, 'Themes', 'Desktop', c['Theme']), dirs_exist_ok=True)
