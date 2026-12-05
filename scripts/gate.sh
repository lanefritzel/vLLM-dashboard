#!/usr/bin/env bash
# The honest gate: build -> unit tests -> smoke. One command, non-zero exit on
# any failure. Every later phase's Definition of done builds on this passing.
# Per-engine smoke sections are composed from scripts/gate-<engine>.sh -- run one
# of those alone while iterating on that engine, instead of the full gate.
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$repo_root"

section() { printf '\n==== %s ====\n' "$1"; }

section "build"
dotnet build

section "unit tests"
dotnet test

section "neuron-map renderer tests (no browser)"
node --test tests/Dashboard.Web.Tests/neuronmap-preview/palettes.test.js
node --test tests/Dashboard.Web.Tests/neuronmap-preview/rank-mode.test.js

venv_dir="$repo_root/.venv"
if [ ! -d "$venv_dir" ]; then
  python3 -m venv "$venv_dir"
fi

bash "$repo_root/scripts/gate-vllm.sh"
bash "$repo_root/scripts/gate-llamacpp.sh"
bash "$repo_root/scripts/gate-strata.sh"

section "supervisor unit tests"
"$venv_dir/bin/pip" install --quiet -r "$repo_root/supervisor/tests/requirements-test.txt"
"$venv_dir/bin/python" -m pytest "$repo_root/supervisor/tests" -v

printf '\ngate.sh: all sections passed.\n'
