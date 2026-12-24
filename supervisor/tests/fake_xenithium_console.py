"""A tiny fake Xenithium console for xenithium_session.py's tests -- just enough of the real
console's behavior (confirmed live against tes.home, 2026-12-22) to exercise XenithiumSession
without a real engine: the X-Xenithium-Console header gate, cookie-based sign-in, GET/PUT
/api/settings/{id} with an optimistic-concurrency `version`, /api/server/* lifecycle calls,
and an /api/events SSE stream the test can push lines onto on demand.
"""
from __future__ import annotations

import json
import queue
import threading
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer


class FakeXenithiumConsole:
    def __init__(self, token: str = "test-token", port: int = 0) -> None:
        self.token = token
        self.requests: list[dict] = []
        self.state = "stopped"
        self.model_id: str | None = None
        self.server_url = "http://0.0.0.0:8087"  # tests can point this at a real fake-health server
        self.settings_version = 1
        self.settings_values: dict[str, str] = {}
        self.unauthorized_once = False  # next authenticated call answers 401, then recovers
        self.catalogue: dict = {"groups": [], "settings": [], "aliases": {}, "removed": []}
        self.plan_result: dict = {"plan": {"loads": True, "cards": [], "problems": []}, "variants": []}
        self.plan_requests: list[dict] = []
        self._lock = threading.Lock()
        self._sessions: set[str] = set()
        self._next_session_id = 1
        self._event_queues: list["queue.Queue[str]"] = []
        handler = self._make_handler()
        self._server = ThreadingHTTPServer(("127.0.0.1", port), handler)
        # An /api/events connection's handler thread blocks on queue.get() for the life of the
        # stream -- daemon_threads=True so a leftover one (the client can disconnect without the
        # server noticing until the next push) never blocks the test process from exiting.
        self._server.daemon_threads = True
        self.port = self._server.server_address[1]
        self._thread = threading.Thread(target=self._server.serve_forever, daemon=True)
        self._thread.start()

    @property
    def base_url(self) -> str:
        return f"http://127.0.0.1:{self.port}"

    def push_event(self, payload: dict) -> None:
        line = f"data: {json.dumps(payload)}\n\n"
        with self._lock:
            queues = list(self._event_queues)
        for q in queues:
            q.put(line)

    def stop(self) -> None:
        self._server.shutdown()
        self._server.server_close()

    def _new_cookie(self) -> str:
        with self._lock:
            session_id = f"sess{self._next_session_id}"
            self._next_session_id += 1
            self._sessions.add(session_id)
        return session_id

    def _is_authed(self, handler: BaseHTTPRequestHandler) -> bool:
        cookie_header = handler.headers.get("Cookie") or ""
        for part in cookie_header.split(";"):
            if "=" in part and part.strip().split("=", 1)[1] in self._sessions:
                return True
        return False

    def _make_handler(self):
        console = self

        class Handler(BaseHTTPRequestHandler):
            def _body(self) -> dict:
                length = int(self.headers.get("Content-Length") or 0)
                raw = self.rfile.read(length) if length else b"{}"
                try:
                    return json.loads(raw) if raw else {}
                except json.JSONDecodeError:
                    return {}

            def _json(self, status: int, payload: dict) -> None:
                body = json.dumps(payload).encode()
                self.send_response(status)
                self.send_header("Content-Type", "application/json")
                self.send_header("Content-Length", str(len(body)))
                self.end_headers()
                self.wfile.write(body)

            def _require_console_header(self) -> bool:
                if self.headers.get("X-Xenithium-Console") != "1":
                    self._json(403, {"error": {"code": "forbidden", "message": "This request did not come from the console."}})
                    return False
                return True

            def _require_auth(self) -> bool:
                if not console._is_authed(self):
                    self._json(401, {"error": {"code": "unauthorized", "message": "Sign in with the console sign-in token."}})
                    return False
                if console.unauthorized_once:
                    console.unauthorized_once = False
                    self._json(401, {"error": {"code": "unauthorized", "message": "Session expired."}})
                    return False
                return True

            def do_POST(self) -> None:  # noqa: N802
                with console._lock:
                    console.requests.append({"method": "POST", "path": self.path})
                if not self._require_console_header():
                    return
                if self.path == "/api/session":
                    body = self._body()
                    if body.get("token") != console.token:
                        self._json(401, {"error": {"code": "unauthorized", "message": "bad token"}})
                        return
                    cookie = console._new_cookie()
                    self.send_response(204)
                    self.send_header("Set-Cookie", f"xen_console_session={cookie}; Path=/; HttpOnly; SameSite=Strict")
                    self.send_header("Content-Length", "0")
                    self.end_headers()
                    return
                if not self._require_auth():
                    return
                if self.path == "/api/server/launch":
                    body = self._body()
                    console.model_id = body.get("model_id")
                    console.state = "loading"
                    self._json(202, {})
                    return
                if self.path == "/api/server/stop":
                    console.state = "stopped"
                    console.model_id = None
                    self._json(202, {})
                    return
                if self.path == "/api/server/restart":
                    console.state = "loading"
                    self._json(202, {})
                    return
                if self.path == "/api/server/cancel":
                    self._json(202, {})
                    return
                if self.path == "/api/plan":
                    body = self._body()
                    if not body.get("model_id"):
                        self._json(400, {"error": {"code": "invalid", "message": "Name the model: {\"model_id\": \"...\"}."}})
                        return
                    with console._lock:
                        console.plan_requests.append(body)
                    self._json(200, console.plan_result)
                    return
                self._json(404, {"error": {"code": "not_found"}})

            def do_PUT(self) -> None:  # noqa: N802
                with console._lock:
                    console.requests.append({"method": "PUT", "path": self.path})
                if not self._require_console_header() or not self._require_auth():
                    return
                if self.path.startswith("/api/settings/"):
                    body = self._body()
                    if body.get("base_version") != console.settings_version:
                        self._json(409, {"error": {"code": "conflict", "message": "stale version"}})
                        return
                    console.settings_values.update(body.get("changes") or {})
                    console.settings_version += 1
                    self._json(200, {"version": console.settings_version})
                    return
                self._json(404, {"error": {"code": "not_found"}})

            def do_GET(self) -> None:  # noqa: N802
                with console._lock:
                    console.requests.append({"method": "GET", "path": self.path})
                if not self._require_console_header() or not self._require_auth():
                    return
                if self.path == "/api/catalogue":
                    self._json(200, console.catalogue)
                    return
                if self.path == "/api/server":
                    self._json(200, {
                        "state": console.state,
                        "model_id": console.model_id,
                        "pid": 12345 if console.state == "serving" else None,
                        "url": console.server_url if console.state in ("serving", "warming") else None,
                        "error": None,
                    })
                    return
                if self.path.startswith("/api/settings/"):
                    self._json(200, {"version": console.settings_version, "values": console.settings_values})
                    return
                if self.path == "/api/events":
                    self.send_response(200)
                    self.send_header("Content-Type", "text/event-stream")
                    self.end_headers()
                    q: "queue.Queue[str]" = queue.Queue()
                    with console._lock:
                        console._event_queues.append(q)
                    try:
                        while True:
                            line = q.get()
                            if line is None:
                                break
                            self.wfile.write(line.encode())
                            self.wfile.flush()
                    except (BrokenPipeError, ConnectionResetError):
                        pass
                    finally:
                        with console._lock:
                            if q in console._event_queues:
                                console._event_queues.remove(q)
                    return
                self._json(404, {"error": {"code": "not_found"}})

            def log_message(self, *args: object) -> None:  # silence
                pass

        return Handler
