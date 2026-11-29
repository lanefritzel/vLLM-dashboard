#!/usr/bin/env bash
# Captures Strata's HTTP surface into tests/fixtures/strata/ for the S2/S4/S5 tests.
# Read-only by construction: only GET requests appear in this file.
set -euo pipefail

BASE="${STRATA_BASE:-http://tes.home:8085}"
repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
OUT="$repo_root/tests/fixtures/strata"
mkdir -p "$OUT"
say() { printf '%s\n' "$1"; }

# plain JSON endpoints
for ep in health api/health status v1/status props v1/models slots config v1/telemetry mcp api/expert-heat v1/telemetery; do
  name="$(echo "$ep" | tr '/' '_')"
  code=$(curl -s -o "$OUT/$name.json" -w '%{http_code}' "$BASE/$ep")
  say "$ep -> HTTP $code -> $name.json"
done

# the three metrics dialects, captured separately
curl -s -o "$OUT/metrics_json.json"            "$BASE/metrics"
curl -s -H 'Accept: text/plain; version=0.0.4' -o "$OUT/metrics_prometheus.txt" "$BASE/metrics"
curl -s -o "$OUT/metrics_prometheus_query.txt" "$BASE/metrics?format=prometheus"
curl -s -o "$OUT/metrics_prometheus_native.txt" "$BASE/metrics/prometheus"
curl -s -o "$OUT/metrics_requests_all.json"     "$BASE/metrics?requests=all"
say 'metrics dialects captured'
