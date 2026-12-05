"""The Strata test double serves enough of the real surface for S3's attach/monitor/proxy
tests: both metrics dialects, the status/props/models/slots/config/expert-heat endpoints,
and a test-only state-control hook (S3.3's live-state transitions)."""
import json
import socket
import subprocess
import sys
import time
import urllib.request
from pathlib import Path

HERE = Path(__file__).parent
FAKE = str(HERE / "fake_strata.py")


def free_port() -> int:
    with socket.socket() as s:
        s.bind(("127.0.0.1", 0))
        return s.getsockname()[1]


def start(*extra):
    port = free_port()
    proc = subprocess.Popen([sys.executable, FAKE, "--port", str(port), "--model", "qwen3.8-flash-next-iq3_xxs", *extra],
                            stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
    for _ in range(50):
        try:
            urllib.request.urlopen(f"http://127.0.0.1:{port}/health", timeout=1)
            return proc, port
        except OSError:
            time.sleep(0.1)
    proc.kill()
    raise AssertionError("fake never came up")


def get(port, path, headers=None):
    req = urllib.request.Request(f"http://127.0.0.1:{port}{path}", headers=headers or {})
    with urllib.request.urlopen(req, timeout=2) as r:
        return r.read().decode(), r.headers.get("Content-Type")


def post(port, path, payload):
    req = urllib.request.Request(f"http://127.0.0.1:{port}{path}", method="POST",
                                 data=json.dumps(payload).encode(), headers={"Content-Type": "application/json"})
    with urllib.request.urlopen(req, timeout=2) as r:
        return json.loads(r.read())


def test_health_reports_the_model_and_loaded_state():
    proc, port = start()
    try:
        body, _ = get(port, "/health")
        assert json.loads(body) == {
            "status": "ok", "max_context": 131072, "images": False, "api_key": False,
            "image_generation": False, "loaded": True, "service": "strata",
            "model": "qwen3.8-flash-next-iq3_xxs",
        }
        # S0 capture: api_health.json is byte-identical to health.json -- same handler, two paths.
        assert get(port, "/api/health")[0] == body
    finally:
        proc.kill()


def test_metrics_dialect_follows_the_accept_header_not_the_default():
    proc, port = start()
    try:
        # No Accept header: Strata's native JSON dialect (S2.1's whole premise).
        body, ctype = get(port, "/metrics")
        assert ctype == "application/json"
        assert json.loads(body)["engine"]["model"] == "qwen3.8-flash-next-iq3_xxs"

        # The header the dashboard actually sends.
        body, ctype = get(port, "/metrics", headers={"Accept": "text/plain; version=0.0.4"})
        assert ctype.startswith("text/plain")
        assert 'vllm:num_requests_running{model_name="qwen3.8-flash-next-iq3_xxs"}' in body

        # The query form, considered and rejected in S2.1 but still something Strata answers.
        body, ctype = get(port, "/metrics?format=prometheus")
        assert ctype.startswith("text/plain")
    finally:
        proc.kill()


def test_status_props_slots_config_and_expert_heat_match_the_captured_shapes():
    proc, port = start()
    try:
        status = json.loads(get(port, "/v1/status")[0])
        assert status["loaded"] is True
        assert status["machine"]["gpu"]["total_mib"] == 32656.0

        props = json.loads(get(port, "/props")[0])
        assert props["total_slots"] == 1

        slots = json.loads(get(port, "/slots")[0])
        assert slots[0]["n_ctx"] == 131072

        config = json.loads(get(port, "/config")[0])
        assert any(k["key"] == "idle_unload_s" for k in config["keys"])

        # Confirmed live (S0): this model doesn't save an expert profile -- a real 404,
        # same as the captured tests/fixtures/strata/api_expert-heat.json, not a 200
        # wrapping an error body (a bug this double had until S5.1 fixed it here).
        try:
            get(port, "/api/expert-heat")
            raise AssertionError("expected a 404")
        except urllib.error.HTTPError as e:
            assert e.code == 404
            assert "expert_profile_save" in json.loads(e.read())["error"]["message"]
    finally:
        proc.kill()


def test_expert_heat_not_saved_yet():
    proc, port = start()
    try:
        post(port, "/__test__/set-expert-heat", {"state": "not_saved_yet", "every_min": 7})
        body = json.loads(get(port, "/api/expert-heat")[0])
        assert body == {"configured": True, "every_min": 7, "saved_at": None}
    finally:
        proc.kill()


def test_expert_heat_too_large():
    proc, port = start()
    try:
        post(port, "/__test__/set-expert-heat", {"state": "too_large", "saved_at": "2026-11-30T00:00:00Z"})
        body = json.loads(get(port, "/api/expert-heat")[0])
        assert body["saved_at"] == "2026-11-30T00:00:00Z"
        assert "too large" in body["error"]
        assert "rank" not in body
    finally:
        proc.kill()


def test_expert_heat_available_with_a_canned_48x512_profile():
    proc, port = start()
    try:
        post(port, "/__test__/set-expert-heat", {
            "state": "available", "saved_at": "2026-11-30T00:00:00Z", "layers": 48, "experts": 512,
        })
        body = json.loads(get(port, "/api/expert-heat")[0])
        assert body["layers"] == 48
        assert body["experts"] == 512
        assert body["ranked"] == 48 * 512
        assert len(body["rank"]) == 48 * 512
        assert body["rank"][0] == 0
        assert body["rank"][-1] == 48 * 512 - 1
    finally:
        proc.kill()


def test_set_state_moves_live_state_in_both_dialects():
    proc, port = start()
    try:
        post(port, "/__test__/set-state", {"state": "generating"})

        prom_body, _ = get(port, "/metrics", headers={"Accept": "text/plain; version=0.0.4"})
        assert 'strata:live_state{model_name="qwen3.8-flash-next-iq3_xxs",state="generating"} 1' in prom_body
        assert 'strata:live_state{model_name="qwen3.8-flash-next-iq3_xxs",state="idle"} 0' in prom_body

        json_body = json.loads(get(port, "/metrics")[0])
        assert json_body["live"]["state"] == "generating"

        v1_status = json.loads(get(port, "/v1/status")[0])
        assert v1_status["loaded"] is True

        post(port, "/__test__/set-state", {"state": "unloaded"})
        assert json.loads(get(port, "/v1/status")[0])["loaded"] is False
    finally:
        proc.kill()


def test_set_state_rejects_an_unconfirmed_state():
    # "queued" and "error" are unconfirmed per S0/S3.3 -- the double must never emit them,
    # so a dashboard test can't accidentally pass by asserting handling of an invented state.
    proc, port = start()
    try:
        req = urllib.request.Request(f"http://127.0.0.1:{port}/__test__/set-state", method="POST",
                                     data=json.dumps({"state": "queued"}).encode())
        try:
            urllib.request.urlopen(req, timeout=2)
            raise AssertionError("expected a 400")
        except urllib.error.HTTPError as e:
            assert e.code == 400
    finally:
        proc.kill()
