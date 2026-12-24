#!/bin/bash
# usage: build.sh <empty folder> <Playnite folder with the add-on installed, for example C:/Playnite>
set -e
here="$(cd "$(dirname "$0")" && pwd)"; playnite="${2:?Playnite folder is missing}"; mkdir -p "$1"; cd "$1"
git init -q src; cd src; git remote add origin https://github.com/darklinkpower/PlayniteExtensionsCollection.git
git sparse-checkout set source/Generic/ExtraMetadataLoader source/Common
git fetch -q --depth 1 --filter=blob:none origin 0d5e7e1193e849c17749925dae1fd47c3e38ca5e; git checkout -q FETCH_HEAD; git log -1 --format='source: %h %s'
git apply --ignore-whitespace "$here/async-trailer.patch"; cd source/Generic/ExtraMetadataLoader; python "$here/local-project.py" "$playnite"
msbuild="${MSBUILD:-/c/Program Files (x86)/Microsoft Visual Studio/18/BuildTools/MSBuild/Current/Bin/MSBuild.exe}"
MSYS2_ARG_CONV_EXCL='*' "$msbuild" Local.csproj /nologo /v:m /t:Rebuild /p:Configuration=Release /p:Platform=AnyCPU /p:OutputPath=out/ | grep -aE "error|-> "
