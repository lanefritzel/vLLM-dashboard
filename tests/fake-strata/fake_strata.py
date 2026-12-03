#!/usr/bin/env python3
"""Fake Strata test double (S3.5), same shape as tests/fake-llamacpp/fake_llamacpp.py.

Serves just enough of Strata's HTTP surface for the dashboard's attach/monitor/proxy
tests to run against, with no GPU and no real Strata binary: /health, /api/health,
/metrics (both dialects -- text/plain by Accept header or ?format=prometheus, JSON
otherwise), /status, /v1/status, /props, /v1/models, /slots, /config,
/api/expert-heat. Metric names, field names and state labels are copied from the real
capture in tests/fixtures/strata/ (S0.2), not invented. Stdlib only.

Strata is attach-only in this app (S0.3: Shape A, one fixed model per instance for its
whole lifetime -- see plan section 3), so unlike fake_llamacpp/fake_vllm this double is
never spawned by the supervisor's ProcessManager; tests start it directly as a
standalone process and point a Strata instance's MetricsUrl/InferenceUrl at it.
"""
from __future__ import annotations

import argparse
import json
import subprocess
import sys
import time
import urllib.error
import urllib.request
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

# The four states S0 confirmed live against tes.home:8085 (plan S3.3/DoD: "queued" and
# "error" are unconfirmed -- this double never emits them, so a test that asserts the UI
# handles them would be asserting an invented fact, not a captured one).
STATES = ("unloaded", "idle", "reading", "generating")

# S5.1: the four states /api/expert-heat can answer with -- see FakeStrataState.expert_heat_response.
EXPERT_HEAT_STATES = ("not_configured", "not_saved_yet", "too_large", "available")

HEALTH_BODY = {
    "status": "ok", "max_context": 131072, "images": False, "api_key": False,
    "image_generation": False, "loaded": True, "service": "strata",
}

CONFIG_BODY = {
    "file": "iq3_xxs-128k.json",
    "keys": [
        {"key": "idle_unload_s", "value": None, "kind": "number",
         "help": "Unload the model after this many seconds without requests (0 or empty: never)"},
        {"key": "vram_reserve_mib", "value": 2048, "kind": "number",
         "help": "VRAM in MiB the engine leaves free for other programs (engine default 700)"},
    ],
}

SLOTS_BODY = [{"id": 0, "n_ctx": 131072, "is_processing": False, "n_prompt_tokens": 0}]

EXPERT_HEAT_BODY = {
    "error": {"message": "this model does not save its expert profile (expert_profile_save in its config)"},
}

PROMETHEUS_TEMPLATE = """# HELP vllm:num_requests_running Requests reading their prompt or generating.
# TYPE vllm:num_requests_running gauge
vllm:num_requests_running{{model_name="{model}"}} {running}
# HELP vllm:num_requests_waiting Requests waiting for their turn.
# TYPE vllm:num_requests_waiting gauge
vllm:num_requests_waiting{{model_name="{model}"}} 0
# HELP vllm:kv_cache_usage_perc The running request's share of the context (1 = full).
# TYPE vllm:kv_cache_usage_perc gauge
vllm:kv_cache_usage_perc{{model_name="{model}"}} 0.0
# HELP vllm:prompt_tokens_total Prompt tokens of the finished requests.
# TYPE vllm:prompt_tokens_total counter
vllm:prompt_tokens_total{{model_name="{model}"}} 0
# HELP vllm:generation_tokens_total Generated tokens.
# TYPE vllm:generation_tokens_total counter
vllm:generation_tokens_total{{model_name="{model}"}} 0
# HELP vllm:request_success_total Finished requests.
# TYPE vllm:request_success_total counter
vllm:request_success_total{{model_name="{model}"}} 0
# HELP vllm:num_preemptions_total Preempted requests (Strata does not preempt).
# TYPE vllm:num_preemptions_total counter
vllm:num_preemptions_total{{model_name="{model}"}} 0
# HELP strata:live_state 1 for what the engine is doing (live.state).
# TYPE strata:live_state gauge
strata:live_state{{model_name="{model}",state="unloaded"}} {s_unloaded}
strata:live_state{{model_name="{model}",state="idle"}} {s_idle}
strata:live_state{{model_name="{model}",state="reading"}} {s_reading}
strata:live_state{{model_name="{model}",state="generating"}} {s_generating}
"""


class FakeStrataState:
    def __init__(self, model: str, initial_state: str = "idle") -> None:
        self.model = model
        self.state = initial_state
        # S5.1: the four states /api/expert-heat can be in. "not_configured" is the real
        # captured 404 (tests/fixtures/strata/api_expert-heat.json) and the default -- the
        # live instance's model does not save a profile, and this double starts the same way.
        self.expert_heat_state = "not_configured"
        self.expert_heat_every_min = 10
        self.expert_heat_saved_at: str | None = None
        self.expert_heat_layers = 48
        self.expert_heat_experts = 512

    @property
    def loaded(self) -> bool:
        return self.state != "unloaded"

    def expert_heat_response(self) -> tuple[int, dict]:
        if self.expert_heat_state == "not_configured":
            return 404, EXPERT_HEAT_BODY
        if self.expert_heat_state == "not_saved_yet":
            return 200, {"configured": True, "every_min": self.expert_heat_every_min, "saved_at": None}
        if self.expert_heat_state == "too_large":
            return 200, {
                "configured": True, "every_min": self.expert_heat_every_min, "saved_at": self.expert_heat_saved_at,
                "error": "the saved profile is too large to show",
            }
        # "available": rank[i] = i for a reproducible, uniquely-ranked cell per position --
        # ranked equals layers*experts so every cell is ranked (no -1s) in this canned profile.
        ranked = self.expert_heat_layers * self.expert_heat_experts
        return 200, {
            "configured": True, "every_min": self.expert_heat_every_min, "saved_at": self.expert_heat_saved_at,
            "layers": self.expert_heat_layers, "experts": self.expert_heat_experts, "ranked": ranked,
            "rank": list(range(ranked)),
        }

    def prometheus_body(self) -> str:
        return PROMETHEUS_TEMPLATE.format(
            model=self.model,
            running=1 if self.state in ("reading", "generating") else 0,
            **{f"s_{s}": (1 if s == self.state else 0) for s in STATES},
        )

    def json_body(self) -> dict:
        # Shape confirmed against the live metrics_json.json capture: engine/live/requests/
        # hardware/hardware_static -- hardware_static.gpu_vram_total_mib reads null on the
        # real instance too (S2.8's reason to never read it).
        return {
            "engine": {"model": self.model, "max_context": 131072, "version": "FAKE-0.0.0"},
            "live": {"state": self.state, "queued": 0},
            "requests": [],
            "hardware": {"gpu_util": 0.0, "gpu_mem_used": 0, "gpu_mem_total": 34242297856, "cpu": 0.0},
            "hardware_static": {"gpu_name": "Fake GPU", "gpu_vram_total_mib": None, "gpu_count": 1},
        }


def make_handler(state: FakeStrataState) -> type[BaseHTTPRequestHandler]:
    class Handler(BaseHTTPRequestHandler):
        server_version = "FakeStrata/1.0"

        def log_message(self, fmt: str, *args: object) -> None:
            print(f"fake-strata: {self.command} {self.path} -> {fmt % args}", flush=True)

        def _json(self, status: int, payload: dict | list) -> None:
            body = json.dumps(payload).encode("utf-8")
            self.send_response(status)
            self.send_header("Content-Type", "application/json")
            self.send_header("Content-Length", str(len(body)))
            self.end_headers()
            self.wfile.write(body)

        def _text(self, status: int, body_text: str, content_type: str) -> None:
            body = body_text.encode("utf-8")
            self.send_response(status)
            self.send_header("Content-Type", content_type)
            self.send_header("Content-Length", str(len(body)))
            self.end_headers()
            self.wfile.write(body)

        def _wants_prometheus(self) -> bool:
            # S2.1's decision, mirrored here: the header or the query string, never the default.
            accept = self.headers.get("Accept", "")
            return "text/plain" in accept or "format=prometheus" in self.path

        def do_GET(self) -> None:  # noqa: N802
            path = self.path.split("?", 1)[0]
            if path in ("/health", "/api/health"):
                self._json(200, {**HEALTH_BODY, "model": state.model, "loaded": state.loaded})
            elif path == "/status":
                self._json(200, {"busy": state.state == "generating", "queued": 0, "phase": state.state})
            elif path == "/v1/status":
                self._json(200, {
                    "service": "strata", "model": state.model, "loaded": state.loaded,
                    "engine": "FAKE-0.0.0",
                    "machine": {"gpu": {"name": "Fake GPU", "used_mib": 0.0, "total_mib": 32656.0,
                                        "util_pct": 0.0, "temp_c": 0.0}},
                })
            elif path == "/props":
                self._json(200, {"model_alias": state.model, "total_slots": 1, "build_info": "Strata FAKE-0.0.0"})
            elif path == "/v1/models":
                self._json(200, {"object": "list", "data": [
                    {"id": state.model, "object": "model", "status": {"value": state.state}}]})
            elif path == "/slots":
                self._json(200, SLOTS_BODY)
            elif path == "/config":
                self._json(200, CONFIG_BODY)
            elif path == "/api/expert-heat":
                status, body = state.expert_heat_response()
                self._json(status, body)
            elif path == "/metrics":
                if self._wants_prometheus():
                    self._text(200, state.prometheus_body(), "text/plain; version=0.0.4; charset=utf-8")
                else:
                    self._json(200, state.json_body())
            else:
                self._json(404, {"error": "not found"})

        def do_POST(self) -> None:  # noqa: N802
            # S4: real Strata chat completions, for the supervisor's smoke test (P06) once
            # this double is spawned as a hosted child -- same shape as fake_llamacpp's.
            if self.path == "/v1/chat/completions":
                length = int(self.headers.get("Content-Length") or 0)
                try:
                    req = json.loads(self.rfile.read(length) or b"{}")
                except json.JSONDecodeError:
                    req = {}
                requested_model = req.get("model")
                if requested_model and requested_model != state.model:
                    self._json(400, {"error": f"model {requested_model!r} != {state.model!r}"})
                    return
                self._json(200, {
                    "id": "fake-strata-cmpl-0", "object": "chat.completion", "model": state.model,
                    "choices": [{"index": 0, "finish_reason": "stop",
                                 "message": {"role": "assistant", "content": "OK"}}],
                })
                return
            # Test-only state control, not part of Strata's real surface: lets S3.3's live-
            # state tests drive a transition without a real engine. Never exposed as a
            # dashboard-facing control -- see S3.2 (deploy/stop/restart/swap stay inert).
            if self.path == "/__test__/set-state":
                length = int(self.headers.get("Content-Length") or 0)
                body = json.loads(self.rfile.read(length) or b"{}")
                new_state = body.get("state")
                if new_state not in STATES:
                    self._json(400, {"error": f"state must be one of {STATES}"})
                    return
                state.state = new_state
                self._json(200, {"state": state.state})
            elif self.path == "/__test__/set-expert-heat":
                # Test-only, same spirit as /__test__/set-state: drives S5.1-S5.3's four
                # /api/expert-heat states without a real profile-saving model.
                length = int(self.headers.get("Content-Length") or 0)
                body = json.loads(self.rfile.read(length) or b"{}")
                new_state = body.get("state")
                if new_state not in EXPERT_HEAT_STATES:
                    self._json(400, {"error": f"state must be one of {EXPERT_HEAT_STATES}"})
                    return
                state.expert_heat_state = new_state
                if "every_min" in body:
                    state.expert_heat_every_min = body["every_min"]
                if "saved_at" in body:
                    state.expert_heat_saved_at = body["saved_at"]
                if "layers" in body:
                    state.expert_heat_layers = body["layers"]
                if "experts" in body:
                    state.expert_heat_experts = body["experts"]
                self._json(200, {"state": state.expert_heat_state})
            else:
                self._json(404, {"error": "not found"})

    return Handler


def main() -> None:
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--host", default="127.0.0.1")
    p.add_argument("--port", type=int, default=8085)
    p.add_argument("--model", default="fake-strata-model")
    p.add_argument("--initial-state", default="idle", choices=STATES,
                   help="S4: boot straight into this state -- e.g. 'unloaded' to simulate a parked model")
    p.add_argument("--exit-after-serving", type=float, default=None,
                   help="S4 (process-lifecycle fix): spawn the real server as a detached child in "
                        "the SAME process group, wait for it to answer /health, then exit THIS "
                        "process after this many more seconds -- mirrors `strata launch --no-tui`'s "
                        "real, confirmed (2026-12-03, tes.home) behaviour: the launcher returns once "
                        "the engine it started is up; the engine keeps serving on its own, reparented "
                        "to whoever spawned the launcher.")
    args = p.parse_args()

    if args.exit_after_serving is not None:
        child_argv = [
            sys.executable, __file__, "--host", args.host, "--port", str(args.port),
            "--model", args.model, "--initial-state", args.initial_state,
        ]
        child = subprocess.Popen(child_argv)  # no start_new_session: stays in OUR group, same as real Strata
        health_url = f"http://{args.host}:{args.port}/health"
        deadline = time.monotonic() + 10
        while time.monotonic() < deadline:
            try:
                with urllib.request.urlopen(health_url, timeout=1) as resp:
                    if resp.status == 200:
                        break
            except (urllib.error.URLError, OSError, ValueError):
                pass
            time.sleep(0.1)
        time.sleep(args.exit_after_serving)
        print(f"fake-strata: launcher exiting after serving -- detached engine pid={child.pid} keeps running", flush=True)
        return

    state = FakeStrataState(args.model, initial_state=args.initial_state)
    server = ThreadingHTTPServer((args.host, args.port), make_handler(state))
    print(f"fake-strata: listening on {args.host}:{args.port}, model={args.model}", flush=True)
    server.serve_forever()


if __name__ == "__main__":
    main()
