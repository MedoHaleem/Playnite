#!/bin/bash
# usage: PRISTINE=<folder with untouched *.db, database.json and windowPositions.json> run-part.sh <work folder> <results folder> <label> <part> <run number> <app folder>
# One short measurement, always from the same library state. Parts: start, data, more, or an app part like "scroll" or "select,filter,group".
W="$1"; R="$2"; L="$3"; P="$4"; N="$5"; APP="$6"; mkdir -p "$R"
rm -f "$W"/library/*.db "$W"/library/*-journal*; cp "${PRISTINE:?}"/*.db "$PRISTINE"/database.json "$W"/library/
cp "$PRISTINE"/windowPositions.json "$W"/userdata/; rm -f "$W"/userdata/fullscreenConfig.json # settings.save writes both, window size would change
F="$R/$L.${P//,/+}.$N.tsv"
case "$P" in start|data|more) "$APP/PlayniteBench.exe" run "$P" "$W" "$F";; *) "$APP/PlayniteBench.exe" run app "$W" "$F" "only=$P";; esac
[ -f "$F.error.txt" ] && { echo "$F failed"; head -5 "$F.error.txt"; }; [ -s "$F" ] || echo "$F is empty"; exit 0
