"""Per-engine behaviour the supervisor needs, looked up by the ENGINE env var (P2, S4).

One place, so DeployRunner and the admin API never hardcode vLLM: which startup tracker
reads the child's output, which argv flag carries the served model name, and what the
status block reports. Default is "vllm" so every existing deployment is unchanged.
"""
from __future__ import annotations

import json
import urllib.error
import urllib.request
from typing import Mapping, Optional

from .startup_phases import StartupTracker
from .startup_phases_llamacpp import LlamaCppStartupTracker
from .startup_phases_strata import StrataStartupTracker

VLLM = "vllm"
LLAMACPP = "llamacpp"
STRATA = "strata"
# No row below in _TRACKERS/_SERVED_NAME_FLAG/_BUILD_INFO_ENGINES, same as Strata's own "on
# purpose" gaps (S4.3): Xenithium never reaches any of that code at all -- DeployRunner routes
# it to a wholly separate console-API-client path (_run_xenithium_deploy, XenithiumSession),
# which never spawns a process or watches its stdout for a startup tracker to read (Xenithium
# Supervisor Integration -- Scoping doc, decision A). Only here so engine_from_env() accepts
# ENGINE=xenithium at all.
XENITHIUM = "xenithium"
ENGINES = (VLLM, LLAMACPP, STRATA, XENITHIUM)

_TRACKERS = {VLLM: StartupTracker, LLAMACPP: LlamaCppStartupTracker, STRATA: StrataStartupTracker}
# Strata has no row here on purpose (S4.3): it has no argv flag for its served name at all --
# the engine reports it, so served_model_name() below returns None for it instead of KeyError,
# and resolve_served_model_name() is how a caller actually gets Strata's name. Xenithium is the
# same story for a different reason: its served name is a XEN_SERVED_NAME setting pushed via
# the console API, never an argv flag (see xenithium_session.py).
_SERVED_NAME_FLAG = {VLLM: "--served-model-name", LLAMACPP: "--alias"}
# Engines whose /props reports a build string the same way llama.cpp's does (confirmed live
# for Strata 2026-12-02: GET /props on a real tes.home instance returned
# "build_info": "Strata 0.1.63", the same field, same shape -- see the S4 doc section 6).
_BUILD_INFO_ENGINES = (LLAMACPP, STRATA)


def engine_from_env(env: Mapping[str, str]) -> str:
    value = (env.get("ENGINE") or VLLM).strip().lower()
    if value not in ENGINES:
        raise ValueError(f"ENGINE={value!r} is not one of {', '.join(ENGINES)}")
    return value


def tracker_for(engine: str):
    """A fresh tracker (they hold per-deploy state)."""
    return _TRACKERS[engine]()


def extract_value(argv: list[str], flag: str) -> Optional[str]:
    """The token after `flag` in argv, or None. The one argv-flag lookup the supervisor uses."""
    if flag in argv:
        idx = argv.index(flag)
        if idx + 1 < len(argv):
            return argv[idx + 1]
    return None


def served_model_name(argv: list[str], engine: str) -> Optional[str]:
    """None for an engine with no argv flag for its served name (Strata) -- not a KeyError.
    Callers that need Strata's name call resolve_served_model_name() instead, once the engine
    itself can answer."""
    flag = _SERVED_NAME_FLAG.get(engine)
    return extract_value(argv, flag) if flag is not None else None


def _get_json(url: str, timeout: float) -> Optional[dict]:
    try:
        with urllib.request.urlopen(url, timeout=timeout) as resp:
            payload = json.loads(resp.read())
    except (urllib.error.URLError, OSError, ValueError, TimeoutError):
        return None
    return payload if isinstance(payload, dict) else None  # a non-object body is "unreadable"


def resolve_served_model_name(engine: str, port: int, timeout: float = 0.5) -> Optional[str]:
    """For an engine that doesn't name its model in argv (S4.3: Strata), ask the engine itself --
    `model_alias` on GET /props first (the server sets it from the loaded model), GET /v1/models'
    first listed id as the fallback, None when neither answers yet (e.g. not up yet). A no-op for
    every other engine, which already has its name from argv via served_model_name()."""
    if engine != STRATA:
        return None
    props = _get_json(f"http://127.0.0.1:{port}/props", timeout)
    if props is not None:
        alias = props.get("model_alias")
        if isinstance(alias, str) and alias:
            return alias
    models = _get_json(f"http://127.0.0.1:{port}/v1/models", timeout)
    if models is not None:
        data = models.get("data")
        if isinstance(data, list) and data and isinstance(data[0], dict):
            first_id = data[0].get("id")
            if isinstance(first_id, str) and first_id:
                return first_id
    return None


def fetch_version(engine: str, port: int, timeout: float = 0.5) -> Optional[str]:
    """The running child's own build string, or None if it can't be read (not up yet, no such
    endpoint). llama-server and Strata both report it as `build_info` on GET /props (confirmed
    against real builds: "b12242-3b4d6ab3f", "Strata 0.1.63"); vLLM's source isn't checked yet,
    so it stays None."""
    if engine not in _BUILD_INFO_ENGINES:
        return None
    payload = _get_json(f"http://127.0.0.1:{port}/props", timeout)
    if payload is None:
        return None
    value = payload.get("build_info")
    return value if isinstance(value, str) and value else None


def model_loaded(engine: str, health_body: dict) -> bool:
    """Whether a 200 GET /health body means the model is actually loaded and can generate, not
    just that the server process is up (S4.6). Strata can answer 200 while its model is parked
    (lazy or idle-unloaded) -- its own `loaded` field is what tells the two apart (confirmed
    live: a real instance's /health carries "loaded": true/false). vLLM and llama.cpp have no
    such split: for them, 200 already means loaded, by definition of their own /health."""
    if engine == STRATA:
        return bool(health_body.get("loaded"))
    return True


def engine_info(engine: str, version: Optional[str] = None) -> dict:
    return {"name": engine, "version": version}
