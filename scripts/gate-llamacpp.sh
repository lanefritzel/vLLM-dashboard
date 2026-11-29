#!/usr/bin/env bash
# llama.cpp-only smoke test: the fake-llamacpp scripted conversation, nothing else.
# Use this while iterating on llama.cpp-specific code; scripts/gate.sh composes every
# engine's script plus the full build and .NET suite for the real regression pass.
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$repo_root"

section() { printf '\n==== %s ====\n' "$1"; }

venv_dir="$repo_root/.venv"
if [ ! -d "$venv_dir" ]; then
  python3 -m venv "$venv_dir"
fi

section "smoke: fake-llamacpp scripted conversation"
"$venv_dir/bin/pip" install --quiet -r "$repo_root/tests/fake-llamacpp/requirements-test.txt"
"$venv_dir/bin/python" -m pytest "$repo_root/tests/fake-llamacpp" -v
