#!/usr/bin/env bash
# Checks a deployed slot before (staging) or after (production) a swap.
#
#   smoke-test.sh <base-url> <expected-slot> <expected-version> [--with-upstream]
#
# 1. /healthz answers 200 (retried while the app starts).
# 2. /api/deployment reports the expected slot and version, so we know the new build is the one answering.
# 3. With --with-upstream: /api/inventory/categories answers 200. That proves the Key Vault reference
#    resolved and the upstream accepted the key, since a bad key gives 502.
set -euo pipefail

base_url="${1:?base url}"
expected_slot="${2:?expected slot}"
expected_version="${3:?expected version}"
with_upstream="${4:-}"

attempts=30
delay=10

echo "Waiting for ${base_url}/healthz ..."
for i in $(seq 1 "$attempts"); do
  status=$(curl -s -o /dev/null -w '%{http_code}' --max-time 10 "${base_url}/healthz" || true)
  if [ "$status" = "200" ]; then
    echo "Healthy after ${i} attempt(s)."
    break
  fi
  if [ "$i" = "$attempts" ]; then
    echo "::error::${base_url}/healthz never answered 200 (last status: ${status})."
    exit 1
  fi
  sleep "$delay"
done

# Right after a deploy or swap the old build can still answer for a moment, so retry until the version matches.
for i in $(seq 1 "$attempts"); do
  info=$(curl -s --max-time 10 "${base_url}/api/deployment" || true)
  slot=$(printf '%s' "$info" | jq -r '.slot // empty' 2>/dev/null || true)
  version=$(printf '%s' "$info" | jq -r '.version // empty' 2>/dev/null || true)
  if [ "$slot" = "$expected_slot" ] && [ "$version" = "$expected_version" ]; then
    echo "Slot '${slot}' runs version ${version} (commit $(printf '%s' "$info" | jq -r '.commit // "unknown"'))."
    break
  fi
  if [ "$i" = "$attempts" ]; then
    echo "::error::Expected slot '${expected_slot}' with version ${expected_version}, got: ${info}"
    exit 1
  fi
  sleep "$delay"
done

if [ "$with_upstream" = "--with-upstream" ]; then
  # The first read waits out the upstream's rate limit (about 11 s), so allow plenty of time.
  status=$(curl -s -o /tmp/categories.json -w '%{http_code}' --max-time 120 "${base_url}/api/inventory/categories" || true)
  if [ "$status" != "200" ]; then
    echo "::error::/api/inventory/categories answered ${status}: $(head -c 500 /tmp/categories.json 2>/dev/null)"
    exit 1
  fi
  echo "Upstream read OK: $(jq -c '.summary' /tmp/categories.json)"
fi
