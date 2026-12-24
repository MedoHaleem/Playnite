#!/bin/bash
# usage: run-tests.sh <work folder> [nunit filter]   compiles all test projects and runs them side by side
MB="/c/Program Files (x86)/Microsoft Visual Studio/18/BuildTools/MSBuild/Current/Bin/MSBuild.exe"
root="$(cd "$(dirname "$0")/../.." && pwd)"; out="${1:?}"; cd "$root/source"; mkdir -p "$out"
MSYS2_ARG_CONV_EXCL='*' "$MB" Playnite.slnx /m /nologo /v:m /p:Configuration=Debug /p:Platform=x86 > "$out/build.log" 2>&1 || { grep -aE ": error" "$out/build.log" | sort -u; echo "BUILD FAILED"; exit 1; }
for p in Playnite.Tests Playnite.DesktopApp.Tests Playnite.FullscreenApp.Tests Playnite.Toolbox.Tests; do
  ( o="$out/$p"; mkdir -p "$o/tmp"; t=$(cygpath -w "$o/tmp"); args=(); [ -n "$2" ] && args=(--where "$2")
    TMP=$t TEMP=$t timeout 110 packages/NUnit.ConsoleRunner.3.20.0/tools/nunit3-console.exe "$(cygpath -w "$PWD/Tests/$p/bin/x86/Debug/net462/win-x86/$p.dll")" "${args[@]}" "--work=$(cygpath -w "$o")" --noheader > "$o/log.txt" 2>&1 ) &
done; wait
for p in Playnite.Tests Playnite.DesktopApp.Tests Playnite.FullscreenApp.Tests Playnite.Toolbox.Tests; do
  echo "== $p"; grep -aE "Test Count|Duration" "$out/$p/log.txt" || tail -5 "$out/$p/log.txt"; grep -aE "^[0-9]+\) (Failed|Error)" -A6 "$out/$p/log.txt" | cut -c1-260
done
