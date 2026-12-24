#!/bin/bash
# usage: update-app.sh <folder of an existing build>   compiles only Playnite itself and copies it there, takes seconds instead of a full build
set -e
MB="/c/Program Files (x86)/Microsoft Visual Studio/18/BuildTools/MSBuild/Current/Bin/MSBuild.exe"
root="$(cd "$(dirname "$0")/../../.." && pwd)"; cd "$root/source"
MSYS2_ARG_CONV_EXCL='*' "$MB" Playnite.DesktopApp/Playnite.DesktopApp.csproj /nologo /v:m /p:Configuration=Release /p:Platform=x86 "/p:SolutionDir=$(cygpath -w "$root/source")\\" 2>&1 | grep -aE "error|-> " || true
out=Playnite.DesktopApp/bin/net462/win-x86
cp "$out"/Playnite.dll "$out"/Playnite.pdb "$out"/Playnite.DesktopApp.exe "$out"/Playnite.DesktopApp.pdb "$1"/
ls -la --time-style=+%H:%M:%S "$1"/Playnite.dll "$1"/Playnite.DesktopApp.exe | awk '{print $6,$7}'
