#!/bin/bash
# usage: run-tests.sh <work folder> [nunit filter]   compiles all test projects and runs them side by side
# Playnite.Tests and full screen tests are split into independent parts, because they take the longest.
MB="/c/Program Files (x86)/Microsoft Visual Studio/18/BuildTools/MSBuild/Current/Bin/MSBuild.exe"
root="$(cd "$(dirname "$0")/../.." && pwd)"; out="${1:?}"; cd "$root/source"; mkdir -p "$out"
MSYS2_ARG_CONV_EXCL='*' "$MB" Playnite.slnx /m /nologo /v:m /p:Configuration=Debug /p:Platform=x86 > "$out/build.log" 2>&1 || { grep -aE ": error" "$out/build.log" | sort -u; echo "BUILD FAILED"; exit 1; }
slow1='class =~ /\.FileSystemTests$/'; slow2='class =~ /\.(ProgramsTests|PathsTests|ComputerTests)$/'; scroll='test =~ /SelectedItemStaysVisible/'
parts=("Playnite.Tests|$slow1" "Playnite.Tests|$slow2" "Playnite.Tests|${slow1/=~/!~} and ${slow2/=~/!~}" "Playnite.DesktopApp.Tests|" "Playnite.FullscreenApp.Tests|$scroll" "Playnite.FullscreenApp.Tests|${scroll/=~/!~}" "Playnite.Toolbox.Tests|")
[ -n "$2" ] && parts=("Playnite.Tests|$2" "Playnite.DesktopApp.Tests|$2" "Playnite.FullscreenApp.Tests|$2" "Playnite.Toolbox.Tests|$2")
rm -f "$out"/part*/log.txt
for i in "${!parts[@]}"; do
  ( p="${parts[$i]%%|*}"; w="${parts[$i]#*|}"; o="$out/part$i"; mkdir -p "$o/tmp"; t=$(cygpath -w "$o/tmp"); args=(); [ -n "$w" ] && args=(--where "$w")
    TMP=$t TEMP=$t timeout 110 packages/NUnit.ConsoleRunner.3.20.0/tools/nunit3-console.exe "$(cygpath -w "$PWD/Tests/$p/bin/x86/Debug/net462/win-x86/$p.dll")" "${args[@]}" "--work=$(cygpath -w "$o")" --noheader > "$o/log.txt" 2>&1 ) &
done; wait
for i in "${!parts[@]}"; do
  l="$out/part$i/log.txt"; echo "== ${parts[$i]%%|*} $(grep -aE "Test Count" "$l" || tail -5 "$l") $(grep -aE "Duration" "$l")"; grep -aE "^[0-9]+\) (Failed|Error)" -A6 "$l" | cut -c1-260
done
