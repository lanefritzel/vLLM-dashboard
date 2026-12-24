"""DeployRunner's Xenithium path end to end, against the fake console (fake_xenithium_console.py)
standing in for the real one confirmed live on tes.home: no process spawned, settings pushed
before launch, deploy progress read from /api/events, and the crash watcher reusing that same
subscription once ready (Xenithium Supervisor Integration -- Scoping doc, decisions A-E).
"""
from __future__ import annotations

import asyncio
import http.server
import json
import socket
import sys
import threading
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent.parent))

from fake_xenithium_console import FakeXenithiumConsole

from supervisor.deploy_runner import DeployRunner, NotServingError
from supervisor.engines import XENITHIUM
from supervisor.log_store import DeploymentArchive
from supervisor.process_manager import ProcessManager
from supervisor.state import StateStore


def free_port() -> int:
    with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as s:
        s.bind(("127.0.0.1", 0))
        return s.getsockname()[1]


def start_fake_engine_health(status: int = 200) -> http.server.ThreadingHTTPServer:
    class H(http.server.BaseHTTPRequestHandler):
        def do_GET(self) -> None:  # noqa: N802
            self.send_response(status)
            self.end_headers()

        def log_message(self, *a: object) -> None:
            pass

    server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), H)
    server.daemon_threads = True
    threading.Thread(target=server.serve_forever, daemon=True).start()
    return server


def start_fake_engine(version: str = "unknown") -> http.server.ThreadingHTTPServer:
    """Serves both the engine's own /health (200, empty -- same as start_fake_engine_health)
    and /xenithium/v1/status (JSON with `version`), for the one test that needs engine_info
    to read a real version string back off the engine, not just confirm it's reachable."""
    class H(http.server.BaseHTTPRequestHandler):
        def do_GET(self) -> None:  # noqa: N802
            if self.path == "/health":
                self.send_response(200)
                self.end_headers()
                return
            self.send_response(200)
            self.send_header("Content-Type", "application/json")
            self.end_headers()
            self.wfile.write(json.dumps({"schema": "xenithium.status/1", "version": version}).encode())

        def log_message(self, *a: object) -> None:
            pass

    server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), H)
    server.daemon_threads = True
    threading.Thread(target=server.serve_forever, daemon=True).start()
    return server


def new_runner(tmp_path, console: FakeXenithiumConsole) -> tuple[DeployRunner, ProcessManager]:
    pm = ProcessManager()
    runner = DeployRunner(
        pm, StateStore(tmp_path / "state.json"), archive=DeploymentArchive(tmp_path),
        engine=XENITHIUM, xenithium_console_url=console.base_url, xenithium_console_token=console.token,
    )
    return runner, pm


def run(coro):
    return asyncio.run(coro)


def test_deploy_pushes_settings_then_launches_and_tracks_progress_from_events(tmp_path):
    console = FakeXenithiumConsole()
    health = start_fake_engine_health()
    try:
        runner, pm = new_runner(tmp_path, console)

        async def scenario():
            task = asyncio.create_task(
                runner.deploy_and_wait(
                    ["--model-id", "model-a"], env={"XEN_CONTEXT": "32768"},
                    deployment_id="d1", health_timeout=10,
                )
            )
            await asyncio.sleep(0.3)  # let sign-in + settings push + launch + watch_thread start
            console.push_event({"state": "loading"})
            await asyncio.sleep(0.1)
            console.push_event({"state": "warming"})
            await asyncio.sleep(0.1)
            console.state = "serving"
            console.server_url = f"http://127.0.0.1:{health.server_address[1]}"
            console.push_event({"state": "serving", "url": console.server_url})
            return await task

        try:
            ok = run(scenario())
        finally:
            pm.stop()

        assert ok is True
        assert runner.state == "ready"
        assert console.model_id == "model-a"
        assert console.settings_values["XEN_CONTEXT"] == "32768"

        # "warming"/"serving" (the console's own state names) are recorded as
        # "warming_up"/"waiting_health" -- SwapCeremonyDialog.razor's step keys (code
        # review, 2026-12-23).
        states = [e.state for e in runner.events_for("d1")]
        assert states == ["starting", "loading", "warming_up", "waiting_health", "ready"]
    finally:
        console.stop()
        health.shutdown()
        health.server_close()


def test_engine_info_reports_the_engines_own_version_once_serving(tmp_path):
    console = FakeXenithiumConsole()
    engine = start_fake_engine(version="xen-0.3.1-abc123")
    try:
        runner, pm = new_runner(tmp_path, console)

        async def scenario():
            task = asyncio.create_task(
                runner.deploy_and_wait(["--model-id", "model-a"], env={}, deployment_id="d1", health_timeout=10)
            )
            await asyncio.sleep(0.3)
            console.state = "serving"
            console.server_url = f"http://127.0.0.1:{engine.server_address[1]}"
            console.push_event({"state": "serving", "url": console.server_url})
            return await task

        try:
            ok = run(scenario())
        finally:
            pm.stop()

        assert ok is True
        assert runner.engine_info == {"name": XENITHIUM, "version": "xen-0.3.1-abc123"}
    finally:
        console.stop()
        engine.shutdown()
        engine.server_close()


def test_engine_info_version_is_none_before_anything_is_serving(tmp_path):
    console = FakeXenithiumConsole()
    try:
        runner, _pm = new_runner(tmp_path, console)
        assert runner.engine_info == {"name": XENITHIUM, "version": None}
    finally:
        console.stop()


def test_deploy_fails_when_the_console_reports_state_failed(tmp_path):
    console = FakeXenithiumConsole()
    try:
        runner, pm = new_runner(tmp_path, console)

        async def scenario():
            task = asyncio.create_task(
                runner.deploy_and_wait(["--model-id", "model-a"], deployment_id="d1", health_timeout=10)
            )
            await asyncio.sleep(0.3)
            console.push_event({"state": "failed", "error": "out of memory"})
            return await task

        try:
            ok = run(scenario())
        finally:
            pm.stop()

        assert ok is False
        assert runner.state == "failed"
        assert runner.last_failure_report is not None
        assert "out of memory" in runner.last_failure_report.log_tail
    finally:
        console.stop()


def test_deploy_reports_a_clear_failure_when_the_console_token_is_wrong(tmp_path):
    console = FakeXenithiumConsole(token="the-real-token")
    try:
        pm = ProcessManager()
        runner = DeployRunner(
            pm, StateStore(tmp_path / "state.json"), archive=DeploymentArchive(tmp_path),
            engine=XENITHIUM, xenithium_console_url=console.base_url,
            xenithium_console_token="a-stale-or-mistyped-token",
        )
        try:
            ok = run(runner.deploy_and_wait(["--model-id", "model-a"], deployment_id="d1", health_timeout=10))
        finally:
            pm.stop()

        assert ok is False
        assert runner.state == "failed"
        assert runner.last_failure_report is not None
        assert runner.last_failure_report.reason == "xenithium_console_auth_failed"
        assert "scripts/console.sh token" in runner.last_failure_report.log_tail
        assert console.model_id is None  # never got past sign-in
    finally:
        console.stop()


def test_deploy_without_a_model_id_fails_fast_with_no_console_calls(tmp_path):
    console = FakeXenithiumConsole()
    try:
        runner, pm = new_runner(tmp_path, console)
        try:
            ok = run(runner.deploy_and_wait([], deployment_id="d1", health_timeout=10))
        finally:
            pm.stop()

        assert ok is False
        assert runner.state == "failed"
        assert console.requests == []  # never even signed in
    finally:
        console.stop()


def test_a_prior_model_is_stopped_before_the_next_one_launches(tmp_path):
    console = FakeXenithiumConsole()
    health = start_fake_engine_health()
    try:
        console.state = "serving"
        console.model_id = "model-old"
        console.server_url = f"http://127.0.0.1:{health.server_address[1]}"
        runner, pm = new_runner(tmp_path, console)

        async def scenario():
            task = asyncio.create_task(
                runner.deploy_and_wait(["--model-id", "model-b"], deployment_id="d1", health_timeout=10)
            )
            await asyncio.sleep(0.3)
            console.push_event({"state": "serving", "url": console.server_url})
            return await task

        try:
            ok = run(scenario())
        finally:
            pm.stop()

        assert ok is True
        assert console.model_id == "model-b"
        stop_calls = [r for r in console.requests if r["method"] == "POST" and r["path"] == "/api/server/stop"]
        assert len(stop_calls) == 1
        states = [e.state for e in runner.events_for("d1")]
        assert states[:2] == ["stopping", "starting"]  # no "releasing_gpu" -- decision D
    finally:
        console.stop()
        health.shutdown()
        health.server_close()


def test_stop_calls_the_consoles_stop_and_reports_vram_already_released(tmp_path):
    console = FakeXenithiumConsole()
    try:
        console.state = "serving"
        console.model_id = "model-a"
        runner, pm = new_runner(tmp_path, console)
        try:
            result = run(runner.stop())
        finally:
            pm.stop()

        assert result == {"state": "idle", "vram": {"released": True, "used_mb": None, "total_mb": None}}
        assert runner.state == "idle"
        stop_calls = [r for r in console.requests if r["method"] == "POST" and r["path"] == "/api/server/stop"]
        assert len(stop_calls) == 1
    finally:
        console.stop()


def test_restart_relaunches_the_last_argv_through_the_full_deploy_pipeline(tmp_path):
    console = FakeXenithiumConsole()
    health = start_fake_engine_health()
    try:
        runner, pm = new_runner(tmp_path, console)

        async def first_deploy():
            task = asyncio.create_task(
                runner.deploy_and_wait(["--model-id", "model-a"], deployment_id="d1", health_timeout=10)
            )
            await asyncio.sleep(0.3)
            console.state = "serving"
            console.server_url = f"http://127.0.0.1:{health.server_address[1]}"
            console.push_event({"state": "serving", "url": console.server_url})
            return await task

        try:
            assert run(first_deploy()) is True

            async def do_restart():
                deployment_id = await runner.restart()
                await asyncio.sleep(0.3)
                console.push_event({"state": "serving", "url": console.server_url})
                for _ in range(50):
                    if runner.current_deployment_id is None:
                        break
                    await asyncio.sleep(0.1)
                return deployment_id

            run(do_restart())
            assert runner.state == "ready"
            assert console.model_id == "model-a"
        finally:
            pm.stop()
    finally:
        console.stop()
        health.shutdown()
        health.server_close()


def test_crash_watch_reuses_the_same_events_subscription_once_ready(tmp_path):
    console = FakeXenithiumConsole()
    health = start_fake_engine_health()
    try:
        runner, pm = new_runner(tmp_path, console)

        async def scenario():
            task = asyncio.create_task(
                runner.deploy_and_wait(["--model-id", "model-a"], deployment_id="d1", health_timeout=10)
            )
            await asyncio.sleep(0.3)
            console.state = "serving"
            console.server_url = f"http://127.0.0.1:{health.server_address[1]}"
            console.push_event({"state": "serving", "url": console.server_url})
            assert await task is True

            # Decision E: the crash watcher reads from the exact same SSE subscription, not a
            # separate GET /api/server poll -- pushing one more event is enough to reach it.
            console.push_event({"state": "stopped", "error": "engine process exited"})
            for _ in range(50):
                if runner.state == "crashed":
                    break
                await asyncio.sleep(0.1)

        try:
            run(scenario())
        finally:
            pm.stop()

        assert runner.state == "crashed"
        assert runner.last_failure_report is not None
        assert "engine process exited" in runner.last_failure_report.log_tail
    finally:
        console.stop()
        health.shutdown()
        health.server_close()


def test_cancel_mid_deploy_calls_the_consoles_cancel_and_goes_idle(tmp_path):
    console = FakeXenithiumConsole()
    try:
        runner, pm = new_runner(tmp_path, console)

        async def scenario():
            deployment_id = runner.start_deploy(["--model-id", "model-a"], health_timeout=10)
            await asyncio.sleep(0.3)  # let it reach "starting" / the launch call
            result = await runner.cancel_deploy(deployment_id)
            return result

        try:
            result = run(scenario())
        finally:
            pm.stop()

        assert result["state"] == "idle"
        assert runner.state == "idle"
        cancel_calls = [r for r in console.requests if r["method"] == "POST" and r["path"] == "/api/server/cancel"]
        assert len(cancel_calls) == 1
    finally:
        console.stop()


def test_restart_rejects_when_nothing_is_serving(tmp_path):
    console = FakeXenithiumConsole()
    try:
        runner, pm = new_runner(tmp_path, console)
        try:
            try:
                run(runner.restart())  # restart() is async (code review re-pass, 2026-12-23)
                assert False, "expected NotServingError"
            except NotServingError:
                pass
        finally:
            pm.stop()
    finally:
        console.stop()
