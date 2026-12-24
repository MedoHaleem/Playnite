#!/bin/bash
# usage: WORK=<scratch folder> run-bench.sh <app folder> <label> [starts=5] [apps=2] [data=1]
# WORK needs: library/ (a COPY), config.template.json, userdata/. Results: $WORK/results/<label>.<part><n>.tsv
APP="$1"; L="$2"; R="${WORK:?set WORK}/results"; mkdir -p "$R"
run() { "$APP/PlayniteBench.exe" run "$1" "$WORK" "$R/$L.$1$2.tsv"; [ -f "$R/$L.$1$2.tsv.error.txt" ] && head -5 "$R/$L.$1$2.tsv.error.txt"; }
run start 0; rm -f "${R:?}/$L.start0.tsv" # warms the disk cache and the JIT profile
for i in $(seq 1 ${3:-5}); do run start $i; done
for i in $(seq 1 ${5:-1}); do run data $i; done
for i in $(seq 1 ${4:-2}); do run app $i; done
ls "$R" | grep "^$L\." | wc -l
