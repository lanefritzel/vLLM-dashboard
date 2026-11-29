#!/usr/bin/env bash
# vLLM-only smoke test: the fake-vllm scripted conversation, nothing else. Use this
# while iterating on vLLM-specific code; scripts/gate.sh composes every engine's
# script plus the full build and .NET suite for the real regression pass.
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$repo_root"

section() { printf '\n==== %s ====\n' "$1"; }

venv_dir="$repo_root/.venv"
if [ ! -d "$venv_dir" ]; then
  python3 -m venv "$venv_dir"
fi

section "smoke: fake-vllm scripted conversation"
"$venv_dir/bin/pip" install --quiet -r "$repo_root/tests/fake-vllm/requirements-test.txt"
"$venv_dir/bin/python" -m pytest "$repo_root/tests/fake-vllm" -v
