#!/bin/bash
# usage: build-bench.sh <app folder>   compiles the benchmark against that Playnite build and puts it in there
# MSBUILD and WORK can be set from outside.
set -e
APP="$1"; HERE="$(cd "$(dirname "$0")" && pwd -W)"
MSBUILD="${MSBUILD:-/c/Program Files (x86)/Microsoft Visual Studio/18/BuildTools/MSBuild/Current/Bin/MSBuild.exe}"
WORK="${WORK:?set WORK to a scratch folder}"
rm -f "$WORK/benchbin/PlayniteBench.exe"
MSYS2_ARG_CONV_EXCL='*' "$MSBUILD" "$HERE/PlayniteBench.csproj" /restore /v:q /nologo /nr:false /p:Configuration=Release "/p:PlayniteBin=$APP" "/p:BaseIntermediateOutputPath=$WORK/obj/" "/p:OutputPath=$WORK/benchbin/" 2>&1 | grep -E "error|rror\(s\)" | sort -u || true
cp "$WORK/benchbin/PlayniteBench.exe" "$WORK/benchbin/PlayniteBench.pdb" "$APP/"
cp "$APP/Playnite.DesktopApp.exe.config" "$APP/PlayniteBench.exe.config"
echo "bench ready in $APP"
