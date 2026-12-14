#!/usr/bin/env bash
# Turns a SampleBot run log (the bot's stdout, run with --trail) into a baseline file: the Idle and Slow lines and the
# teleport hop telemetry, with a summary at the top, so a later stage's run can be compared with it
# (docs/architecture.md, section 12.1: "a new stretch over 200 ms is a regression that blocks the stage").
#
# Usage: tests/baselines/baseline.sh <run.log> [what the run did] > tests/baselines/<name>.txt
#
# Kept in full: every Idle line over 200 ms, every Slow line, every "Teleported N times" line. Idle lines of 200 ms or
# less are only counted. Lines are kept as logged, the time of day included.
set -euo pipefail
log=${1:?usage: baseline.sh <run.log> [what the run did]}
what=${2:-}

first=$(grep -m1 -oE '^\[[0-9:]+\]' "$log" | tr -d '[]' || true)
last=$(grep -oE '^\[[0-9:]+\]' "$log" | tail -1 | tr -d '[]' || true)
echo "# SampleBot baseline: Idle and Slow lines and teleport hop telemetry"
echo "# Log: $(basename "$log"), $first to $last"
[ -n "$what" ] && echo "# Run: $what"
grep -m1 -E '^Seed ' "$log" | sed 's/^/# /' || true
grep -m1 'Screenshot trail:' "$log" | sed -E 's/^\[[0-9:]+\] /# /' || true
echo "# Areas arrived in: $(grep -oE 'arrived-in-[A-Za-z0-9]+' "$log" | sed 's/arrived-in-//' | uniq | paste -sd' ' -)"
echo

echo "== Summary"
grep -oE '\] Idle [0-9]+ ms( across a load| in town)?:' "$log" | awk '
  { ms = $3; ctx = ($5 == "across") ? "across a load" : ($5 == "in") ? "in town" : "in the field"
    n[ctx]++; t[ctx] += ms; if (ms > 200) { o[ctx]++; ot[ctx] += ms } if (ms > max[ctx]) max[ctx] = ms }
  END {
    split("in the field|in town|across a load", ks, "|")
    for (i = 1; i <= 3; i++) { k = ks[i]
      printf "Idle %-14s %5d lines, %8d ms in all; over 200 ms: %4d lines, %8d ms; longest %d ms\n", k ":", n[k], t[k], o[k], ot[k], max[k] }
  }'
slow=$(grep -cE '] Slow[ :]' "$log" || true)
echo "Slow lines: $slow"
grep -E '\] Teleported ([0-9]+ times|once)' "$log" | awk '
  { for (i = 1; i <= NF; i++) if ($i == "Teleported") hops += $(i + 1) == "once" ? 1 : $(i + 1)
    trips++
    match($0, /a cast [0-9,]+ s/); c = substr($0, RSTART + 7, RLENGTH - 9); gsub(/,/, ".", c); sc += c
    match($0, /between hops [0-9,]+ s/); b = substr($0, RSTART + 13, RLENGTH - 15); gsub(/,/, ".", b); sb += b
    match($0, /[0-9]+ casts that did not move her/); nm += substr($0, RSTART, RLENGTH) + 0
  }
  END { if (trips) printf "Teleport: %d trips, %d hops; a cast %.2f s and between hops %.2f s (means over trips); %d casts that did not move her\n", trips, hops, sc / trips, sb / trips, nm
        else print "Teleport: no trips" }'
echo

echo "== Idle lines over 200 ms"
grep -E '\] Idle [0-9]+ ms' "$log" | awk '{ if ($3 + 0 > 200) print }'
echo

echo "== Slow lines"
grep -E '] Slow[ :]' "$log" || true
echo

echo "== Teleport hop telemetry"
grep -E '\] Teleported ([0-9]+ times|once)' "$log" || true
