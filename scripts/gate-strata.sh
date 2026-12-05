#!/usr/bin/env bash
# Strata-only smoke test: the fake-strata double, nothing else. Strata is attach-only
# (S0.3: Shape A), so unlike fake-llamacpp/fake-vllm this double is never spawned by the
# supervisor -- it only backs the dashboard's own attach/monitor/proxy tests (S3).
# Use this while iterating on Strata-specific code; scripts/gate.sh composes every
# engine's script plus the full build and .NET suite for the real regression pass.
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$repo_root"

section() { printf '\n==== %s ====\n' "$1"; }

venv_dir="$repo_root/.venv"
if [ ! -d "$venv_dir" ]; then
  python3 -m venv "$venv_dir"
fi

section "smoke: fake-strata surface"
"$venv_dir/bin/pip" install --quiet -r "$repo_root/tests/fake-strata/requirements-test.txt"
"$venv_dir/bin/python" -m pytest "$repo_root/tests/fake-strata" -v
