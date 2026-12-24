"""XenithiumSession against a fake console (fake_xenithium_console.py) standing in for the
real one confirmed live on tes.home (2026-12-22): the X-Xenithium-Console header gate,
cookie sign-in with a 401-then-retry-once recovery, GET/PUT /api/settings/{id}'s optimistic
concurrency, the /api/server/* lifecycle calls, and the /api/events SSE stream.
"""
from __future__ import annotations

import http.server
import sys
import threading
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent.parent))

from fake_xenithium_console import FakeXenithiumConsole

from supervisor.xenithium_session import XenithiumApiError, XenithiumSession, _engine_health_url


def new_console() -> FakeXenithiumConsole:
    return FakeXenithiumConsole()


def test_sign_in_sets_a_cookie_from_the_set_cookie_header():
    console = new_console()
    try:
        session = XenithiumSession(console.base_url, console.token)
        session.sign_in()
        assert session._cookie is not None
        assert session._cookie.startswith("xen_console_session=")
    finally:
        console.stop()


def test_sign_in_rejects_the_wrong_token():
    console = new_console()
    try:
        session = XenithiumSession(console.base_url, "wrong-token")
        try:
            session.sign_in()
            assert False, "expected XenithiumApiError"
        except XenithiumApiError:
            pass
    finally:
        console.stop()


def test_status_reflects_the_consoles_current_state():
    console = new_console()
    try:
        session = XenithiumSession(console.base_url, console.token)
        status = session.status()
        assert status.state == "stopped"
        assert status.model_id is None

        console.state = "serving"
        console.model_id = "model-a"
        status = session.status()
        assert status.state == "serving"
        assert status.model_id == "model-a"
        assert status.url == "http://0.0.0.0:8087"
    finally:
        console.stop()


def test_a_401_mid_session_signs_in_again_and_retries_once():
    console = new_console()
    try:
        session = XenithiumSession(console.base_url, console.token)
        session.sign_in()
        console.unauthorized_once = True  # the fake 401s exactly the next authed call
        status = session.status()  # must recover transparently, not raise
        assert status.state == "stopped"
    finally:
        console.stop()


def test_push_settings_reads_version_fresh_and_applies_changes():
    console = new_console()
    try:
        session = XenithiumSession(console.base_url, console.token)
        session.push_settings("model-a", {"XEN_CONTEXT": "32768"})
        assert console.settings_values["XEN_CONTEXT"] == "32768"
        assert console.settings_version == 2  # bumped by the one PUT
    finally:
        console.stop()


def test_get_catalogue_returns_the_consoles_catalogue():
    console = new_console()
    try:
        console.catalogue = {"groups": ["Model & network"], "settings": [{"key": "XEN_SLOTS"}], "aliases": {}, "removed": []}
        session = XenithiumSession(console.base_url, console.token)
        assert session.get_catalogue() == console.catalogue
    finally:
        console.stop()


def test_get_settings_returns_version_and_values():
    console = new_console()
    try:
        console.settings_values = {"XEN_CONTEXT": "32768"}
        session = XenithiumSession(console.base_url, console.token)
        data = session.get_settings("model-a")
        assert data == {"version": 1, "values": {"XEN_CONTEXT": "32768"}}
    finally:
        console.stop()


def test_plan_sends_model_id_values_and_variants():
    console = new_console()
    try:
        console.plan_result = {"plan": {"loads": True, "cards": [], "problems": []}, "variants": [{"value": "65536", "plan": {"loads": True}}]}
        session = XenithiumSession(console.base_url, console.token)
        result = session.plan("model-a", values={"XEN_SLOTS": "16"}, variant_key="XEN_KV_POOL_TOKENS", variant_values=["auto", "65536"])
        assert result == console.plan_result
        assert console.plan_requests[-1] == {
            "model_id": "model-a",
            "values": {"XEN_SLOTS": "16"},
            "variants": {"key": "XEN_KV_POOL_TOKENS", "values": ["auto", "65536"]},
        }
    finally:
        console.stop()


def test_plan_without_variants_or_values_sends_only_model_id():
    console = new_console()
    try:
        session = XenithiumSession(console.base_url, console.token)
        session.plan("model-a")
        assert console.plan_requests[-1] == {"model_id": "model-a"}
    finally:
        console.stop()


def test_launch_stop_restart_cancel_reach_the_right_endpoints():
    console = new_console()
    try:
        session = XenithiumSession(console.base_url, console.token)
        session.launch("model-a")
        assert console.model_id == "model-a"
        assert console.state == "loading"

        console.state = "serving"
        session.stop()
        assert console.state == "stopped"
        assert console.model_id is None

        console.state = "serving"
        session.restart(drain_timeout_s=30.0)
        assert console.state == "loading"

        session.cancel()
        paths = [r["path"] for r in console.requests if r["method"] == "POST"]
        assert "/api/server/cancel" in paths
    finally:
        console.stop()


def test_is_serving_is_false_on_any_console_error():
    session = XenithiumSession("http://127.0.0.1:1", "whatever-token")  # nothing listening there
    assert session.is_serving() is False


def test_engine_health_url_rewrites_the_binding_host_to_loopback():
    assert _engine_health_url("http://0.0.0.0:8087") == "http://127.0.0.1:8087/health"


def test_engine_health_probes_the_rewritten_url():
    class HealthHandler(http.server.BaseHTTPRequestHandler):
        def do_GET(self) -> None:  # noqa: N802
            self.send_response(200)
            self.end_headers()

        def log_message(self, *args: object) -> None:
            pass

    server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), HealthHandler)
    port = server.server_address[1]
    thread = threading.Thread(target=server.serve_forever, daemon=True)
    thread.start()
    try:
        session = XenithiumSession("http://127.0.0.1:1", "token")  # console unused by this call
        assert session.engine_health(f"http://0.0.0.0:{port}") is True
    finally:
        server.shutdown()
        server.server_close()


def test_engine_version_reads_the_version_field_off_the_engines_own_status():
    class StatusHandler(http.server.BaseHTTPRequestHandler):
        def do_GET(self) -> None:  # noqa: N802
            self.send_response(200)
            self.send_header("Content-Type", "application/json")
            self.end_headers()
            self.wfile.write(b'{"schema":"xenithium.status/1","version":"unknown"}')

        def log_message(self, *args: object) -> None:
            pass

    server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), StatusHandler)
    port = server.server_address[1]
    thread = threading.Thread(target=server.serve_forever, daemon=True)
    thread.start()
    try:
        session = XenithiumSession("http://127.0.0.1:1", "token")  # console unused by this call
        assert session.engine_version(f"http://0.0.0.0:{port}") == "unknown"
    finally:
        server.shutdown()
        server.server_close()


def test_engine_version_is_none_when_the_engine_is_unreachable():
    session = XenithiumSession("http://127.0.0.1:1", "token")
    assert session.engine_version("http://127.0.0.1:1") is None


def test_watch_events_delivers_pushed_payloads_until_stopped():
    console = new_console()
    try:
        session = XenithiumSession(console.base_url, console.token)
        received: list[dict] = []
        stop = threading.Event()
        thread = threading.Thread(target=session.watch_events, args=(received.append, stop), daemon=True)
        thread.start()
        time.sleep(0.2)  # let the GET /api/events connection actually establish
        console.push_event({"type": "server", "state": "loading"})
        console.push_event({"type": "server", "state": "serving"})
        for _ in range(50):
            if len(received) >= 2:
                break
            time.sleep(0.1)
        stop.set()
        console.push_event({"type": "server", "state": "noop"})  # unblocks the queue.get()
        thread.join(timeout=5)
        assert [e["state"] for e in received] == ["loading", "serving"]
    finally:
        console.stop()
