#!/usr/bin/env bash
# Refreshes test/fixtures from a running MinimalApi sample: dotnet run --project samples/MinimalApi
set -euo pipefail
base="${1:-http://localhost:5080}"
out="$(dirname "$0")/../test/fixtures"
token() { curl -s -D - -o /dev/null "$base$1" | tr -d '\r' | awk 'tolower($1) == "x-debug-token:" { print $2 }'; }
# First, so the list's three newest stay the ones below.
t="$(token /lab/search)"
sleep 0.2
curl -s "$base/_profiler/api/profiles/$t" | python3 -m json.tool > "$out/search.json"
curl -s "$base/_profiler/api/profiles/$t/findings" | python3 -m json.tool > "$out/findings.json"
for name in health:/health fixed:/lab/fixed nplus1:/lab/nplus1; do
  t="$(token "${name#*:}")"
  sleep 0.2
  curl -s "$base/_profiler/api/profiles/$t" | python3 -m json.tool > "$out/${name%%:*}.json"
done
curl -s "$base/_profiler/api/profiles/$t/fixes" | python3 -m json.tool > "$out/fixes.json"
curl -s "$base/_profiler/api/profiles?limit=3" | python3 -m json.tool > "$out/list.json"
curl -s "$base/_profiler/api/stats" | python3 -m json.tool > "$out/stats.json"
