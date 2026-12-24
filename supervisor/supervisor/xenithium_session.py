"""Xenithium's console-API-client lifecycle (S5, Xenithium Integration doc section 8/12.8+):
no process for this supervisor to spawn or watch -- the console already running at
XEN_CONSOLE_URL owns the engine process, its lifecycle, and its VRAM. This session only
ever talks HTTP to that console, and to the engine's own /health once it reports serving.

Confirmed live against tes.home (2026-12-22): POST /api/session signs in (cookie-based,
needs the X-Xenithium-Console header the real console SPA always sends or the console 403s
it as "did not come from the console"); GET /api/server reports state in
{stopped,loading,warming,serving,stopping,restarting,failed} plus pid/url/error; GET
/api/events is an SSE stream pushing the same kind of state changes live; PUT
/api/settings/{model_id} takes the `version` GET /api/settings/{model_id} returns, as an
optimistic-concurrency token; stopping a server and the OS process actually exiting happen
in the same instant (confirmed via `ps -p <pid>` during a real stop/relaunch cycle), so
there is no separate VRAM-release wait to model here, unlike every other engine.

Deliberately mirrors the tiny public surface DeployRunner's ProcessManager-based path
already exposes -- launch/stop/restart/cancel/is_serving -- so deploy_runner.py's own
state-machine code barely has to branch between the two.
"""
from __future__ import annotations

import json
import threading
import time
import urllib.error
import urllib.parse
import urllib.request
from dataclasses import dataclass
from typing import Callable, Optional

# Every request the console's own frontend sends carries this -- without it the console
# answers 403 "This request did not come from the console", confirmed live.
_CONSOLE_HEADER = {"X-Xenithium-Console": "1"}
# Fixed, short delay between /api/events reconnect attempts -- same spirit as the dashboard's
# own XenithiumLiveTickReader/XenithiumLiveTickHostedService reconnecting its SSE consumer,
# kept deliberately simple (no backoff) since a console that is actually gone for a while is
# a deploy failure the health/crash-watch logic above this will already surface.
RECONNECT_DELAY_SECONDS = 2.0


class XenithiumApiError(Exception):
    """A console API call failed outright or answered with a non-2xx status."""


@dataclass(frozen=True)
class XenithiumServerStatus:
    """GET /api/server, trimmed to the fields deploy_runner.py's state machine needs."""

    state: str
    model_id: Optional[str]
    pid: Optional[int]
    url: Optional[str]
    error: Optional[str]

    @classmethod
    def from_json(cls, data: dict) -> "XenithiumServerStatus":
        return cls(
            state=data.get("state") or "stopped",
            model_id=data.get("model_id"),
            pid=data.get("pid"),
            url=data.get("url"),
            error=data.get("error"),
        )


def _engine_url(server_url: str, path: str) -> str:
    """GET /api/server's own `url` is the console's bind address (e.g.
    "http://0.0.0.0:8087") -- not reachable as-is. network_mode: host (confirmed live) means
    127.0.0.1 always reaches the same engine, so this only ever rewrites the host part, for
    whichever of the engine's own endpoints the caller needs (`/health`, `/xenithium/v1/status`)."""
    parsed = urllib.parse.urlsplit(server_url)
    netloc = f"127.0.0.1:{parsed.port}" if parsed.port else "127.0.0.1"
    return urllib.parse.urlunsplit(("http", netloc, f"{parsed.path.rstrip('/')}{path}", "", ""))


def _engine_health_url(server_url: str) -> str:
    return _engine_url(server_url, "/health")


class XenithiumSession:
    """One console sign-in plus the calls the Xenithium deploy path needs. Not safe for
    concurrent callers beyond what deploy_runner.py already serializes (one deploy in flight
    at a time, same lock as every other engine)."""

    def __init__(self, console_base_url: str, token: str) -> None:
        self._base = console_base_url.rstrip("/")
        self._token = token
        self._cookie: Optional[str] = None

    def sign_in(self, timeout: float = 5.0) -> None:
        req = urllib.request.Request(
            f"{self._base}/api/session",
            method="POST",
            data=json.dumps({"token": self._token}).encode(),
            headers={**_CONSOLE_HEADER, "Content-Type": "application/json"},
        )
        try:
            with urllib.request.urlopen(req, timeout=timeout) as resp:
                cookie = resp.headers.get("Set-Cookie")
        except (urllib.error.URLError, OSError, ValueError) as exc:
            raise XenithiumApiError(f"console sign-in failed: {exc}") from exc
        if not cookie:
            raise XenithiumApiError("console sign-in returned no session cookie")
        self._cookie = cookie.split(";", 1)[0]

    def _request(self, method: str, path: str, body: Optional[dict] = None, timeout: float = 10.0, _retried: bool = False) -> dict:
        if self._cookie is None:
            self.sign_in(timeout=timeout)
        headers = dict(_CONSOLE_HEADER)
        headers["Cookie"] = self._cookie  # type: ignore[assignment]
        data = None
        if body is not None:
            data = json.dumps(body).encode()
            headers["Content-Type"] = "application/json"
        req = urllib.request.Request(f"{self._base}{path}", method=method, data=data, headers=headers)
        try:
            with urllib.request.urlopen(req, timeout=timeout) as resp:
                raw = resp.read()
                return json.loads(raw) if raw else {}
        except urllib.error.HTTPError as exc:
            if exc.code == 401 and not _retried:
                # The cookie session expired -- sign in once more and retry exactly once,
                # the same recovery the console's own SPA does on a 401.
                self._cookie = None
                return self._request(method, path, body, timeout, _retried=True)
            raise XenithiumApiError(f"{method} {path} -> HTTP {exc.code}") from exc
        except (urllib.error.URLError, OSError, ValueError) as exc:
            raise XenithiumApiError(f"{method} {path} failed: {exc}") from exc

    def status(self) -> XenithiumServerStatus:
        return XenithiumServerStatus.from_json(self._request("GET", "/api/server"))

    def _settings_version(self, model_id: str) -> int:
        encoded = urllib.parse.quote(model_id, safe="")
        data = self._request("GET", f"/api/settings/{encoded}")
        return int(data["version"])

    def get_catalogue(self) -> dict:
        """GET /api/catalogue: the engine-wide list of every named setting (key, name,
        group, type, values/min/max, default, help) -- confirmed live 2026-12-23. Not
        model-specific, so safe to call with no model chosen yet."""
        return self._request("GET", "/api/catalogue")

    def get_settings(self, model_id: str) -> dict:
        """GET /api/settings/{model_id}: the model's current saved values plus `version`,
        the same field push_settings' own _settings_version reads -- exposed here as its
        own call for read-only callers (recipe editor category groups) that have no
        intent to write."""
        encoded = urllib.parse.quote(model_id, safe="")
        return self._request("GET", f"/api/settings/{encoded}")

    def plan(
        self,
        model_id: str,
        values: Optional[dict[str, str]] = None,
        variant_key: Optional[str] = None,
        variant_values: Optional[list[str]] = None,
    ) -> dict:
        """POST /api/plan: the memory-plan preview (Appendix D.4/Appendix E) -- what this
        model would use if launched with `values` (falls back to the model's current
        saved values when omitted), plus up to 16 `variant_values` of one `variant_key`
        compared side by side. Never touches the live server (confirmed live 2026-12-23:
        a running server's own state is untouched by this call)."""
        body: dict = {"model_id": model_id}
        if values is not None:
            body["values"] = values
        if variant_key and variant_values:
            body["variants"] = {"key": variant_key, "values": variant_values}
        return self._request("POST", "/api/plan", body)

    def push_settings(self, model_id: str, values: dict[str, str]) -> None:
        """Always called right before launch (decided, not conditional on whether the recipe
        changed): one cheap GET+PUT, and avoids tracking/diffing against the last-applied
        settings ourselves. `version` is read fresh every time -- optimistic concurrency
        against a console-UI edit made in between."""
        encoded = urllib.parse.quote(model_id, safe="")
        version = self._settings_version(model_id)
        self._request("PUT", f"/api/settings/{encoded}", {"base_version": version, "changes": values})

    def launch(self, model_id: str) -> None:
        self._request("POST", "/api/server/launch", {"model_id": model_id})

    def stop(self) -> None:
        self._request("POST", "/api/server/stop", {})

    def restart(self, drain_timeout_s: float = 120.0) -> None:
        self._request("POST", "/api/server/restart", {"drain_timeout_s": drain_timeout_s})

    def cancel(self) -> None:
        self._request("POST", "/api/server/cancel", {})

    def is_serving(self) -> bool:
        try:
            return self.status().state == "serving"
        except XenithiumApiError:
            return False

    def engine_health(self, server_url: str, timeout: float = 2.0) -> bool:
        """The final readiness check once the console itself reports `serving` -- the engine's
        own /health, same 200-empty-body shape vLLM/llama.cpp's _quick_health_check already
        expects (confirmed live on tes.home)."""
        try:
            with urllib.request.urlopen(_engine_health_url(server_url), timeout=timeout) as resp:
                return resp.status == 200
        except (urllib.error.URLError, OSError, ValueError):
            return False

    def engine_version(self, server_url: str, timeout: float = 2.0) -> Optional[str]:
        """The engine's own build string, straight from GET /xenithium/v1/status's `version`
        field (section 4.3/7 of the Xenithium Integration doc) -- whatever it says, including
        the literal "unknown" an image built without XEN_BUILD_REV reports (that caveat is the
        caller's to show, not this method's to hide). None when the engine isn't reachable yet
        or the field is missing/empty."""
        try:
            with urllib.request.urlopen(_engine_url(server_url, "/xenithium/v1/status"), timeout=timeout) as resp:
                payload = json.loads(resp.read())
        except (urllib.error.URLError, OSError, ValueError):
            return None
        if not isinstance(payload, dict):
            return None
        value = payload.get("version")
        return value if isinstance(value, str) and value else None

    def watch_events(self, on_event: Callable[[dict], None], stop: threading.Event) -> None:
        """Blocking -- run this via asyncio.to_thread, the same pattern every other blocking
        call in deploy_runner.py already uses. Reconnects after RECONNECT_DELAY_SECONDS on any
        failure until `stop` is set; the caller (DeployRunner) owns the thread's lifetime and
        decides what `on_event` does with each pushed state -- both the deploy-progress state
        machine and post-ready crash-watch read from this one stream (decision E)."""
        while not stop.is_set():
            try:
                if self._cookie is None:
                    self.sign_in()
                req = urllib.request.Request(
                    f"{self._base}/api/events",
                    headers={**_CONSOLE_HEADER, "Accept": "text/event-stream", "Cookie": self._cookie},
                )
                with urllib.request.urlopen(req, timeout=None) as resp:
                    for raw_line in resp:
                        if stop.is_set():
                            return
                        line = raw_line.decode("utf-8", "replace").strip()
                        if not line.startswith("data:"):
                            continue
                        try:
                            payload = json.loads(line[len("data:"):].strip())
                        except ValueError:
                            continue
                        on_event(payload)
            except (urllib.error.URLError, OSError, ValueError, XenithiumApiError):
                # XenithiumApiError included: self.sign_in() above raises that, not one of
                # the other three, on a bad token -- without it here, this thread (started
                # before the deploy's own launch() call can report that same failure) would
                # raise unhandled instead of quietly backing off like every other drop does.
                if stop.is_set():
                    return
                time.sleep(RECONNECT_DELAY_SECONDS)
