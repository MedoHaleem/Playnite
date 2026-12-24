#!/bin/bash
# usage: WORK=<work folder> check-resources.sh <app folder> <themes folder>   every resource has to be the same with and without the index
app=$1; r=$WORK/res; rm -rf "${r:?}"; mkdir -p "$r"
check() { for i in off on; do "$app/PlayniteBench.exe" run resources "$WORK" "$r/$1.$i.txt" $2 "$3" $([ $i = on ] && echo index); done
  printf "%-32s keys %s, dictionaries %s -> %s, different: %s, errors: %s\n" "$1" "$(grep -a -m1 "^keys" "$r/$1.off.txt" | cut -d' ' -f2)" "$(cat "$r/$1.off.txt.count")" "$(cat "$r/$1.on.txt.count")" "$(diff "$r/$1.off.txt" "$r/$1.on.txt" | grep -c '^[<>]')" "$(ls "$r" | grep -c "^$1.*error")"; }
check fullscreen fullscreen - ; check desktop desktop -
for t in "$2"/Desktop/*/; do n=$(basename "$t"); [ "$n" = Default ] || check "$([ ${#n} -gt 22 ] && echo "${n: -22}" || echo "$n")" desktop "${t%/}"; done
