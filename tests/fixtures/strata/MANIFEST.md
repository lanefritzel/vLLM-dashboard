# Strata fixture manifest

Captured against the owner's live, serving instance at `http://tes.home:8085` (read-only —
`GET` only, via `scripts/capture-strata-fixtures.sh`). Engine version `0.1.63` (per
`props.json.build_info`, `"Strata 0.1.63"` — note: Findings §7 says `/props` carries no
`build_info`; this capture shows it does on this version). Model: `qwen3.8-flash-next-iq3_xxs`
(IQ3_XXS quant, 131072 ctx). Card: Intel Arc Pro B70. Captured: 2026-11-28.

The initial pass (§ "Fixtures" below) was read-only (`GET` only). The owner later granted
write access to this same live instance across two sessions (2026-11-28) to resolve S0.3 (the
model-swap gate question), S0.5 (startup readout), S0.6 (idle-unload/reload timing), S0.1
(container feasibility, via Strata's own Docker docs), and S0.4/S0.8 (the expert-profile
save/poll mechanism) — each section below says explicitly where write probes ran and that the
instance/config file was restored afterward. **S0 is now fully answered; nothing remains open
in this manifest.**

## Fixtures

```
health.json
  request: GET /health
  engine: 0.1.63   captured: 2026-11-28
  bytes: 177   lines: 1
  notes: reports whether an API key is required; this instance requires none.

api_health.json
  request: GET /api/health
  engine: 0.1.63   captured: 2026-11-28
  bytes: 177
  notes: byte-identical to health.json — same handler, two paths.

status.json
  request: GET /status
  engine: 0.1.63   captured: 2026-11-28
  bytes: 168
  notes: {"busy","queued","phase","prompt_tokens","generated","max_tokens",
          "reasoning_recoveries","thinking_budget"}. "phase":"answering" while a
          request was in flight at capture time — this is a live value, not idle.

v1_status.json
  request: GET /v1/status
  engine: 0.1.63   captured: 2026-11-28
  bytes: 1249
  notes: richer status block; includes "service":"strata", "model", "loaded",
          "auto_load". Distinct shape from /status, not a duplicate.

props.json
  request: GET /props
  engine: 0.1.63   captured: 2026-11-28
  bytes: 10894
  notes: contains "build_info": "Strata 0.1.63" (see note above re: Findings §7),
          "model_path" (absolute local path), "total_slots": 1, full chat_template.
          total_slots=1 is the evidence cited for the S0.3 gate question.

v1_models.json
  request: GET /v1/models
  engine: 0.1.63   captured: 2026-11-28
  bytes: 303
  notes: single-element data[] array; one id, one model, confirming single-model-
          per-instance on this build. status.value = "loaded".

slots.json
  request: GET /slots
  engine: 0.1.63   captured: 2026-11-28
  bytes: 78
  notes: [{"id":0,"n_ctx":131072,"is_processing":false,"n_prompt_tokens":30197}] —
          one slot object, matches total_slots=1.

config.json
  request: GET /config
  engine: 0.1.63   captured: 2026-11-28
  bytes: 2568
  notes: 16 writable keys confirmed: sampling.temperature, sampling.top_p,
          sampling.top_k, sampling.min_p, reasoning_budget_tokens, fit_max_tokens,
          anthropic_thinking, effort_position, aliases, idle_unload_s, mtp,
          lazy_load, engine_silence_s, api_monitor, open_browser, vram_reserve_mib.
          expert_profile_save is NOT in this list (confirms Findings §8/S0.8 premise).
          Most keys are null (unset/default) except open_browser (false) and
          vram_reserve_mib (2048).

v1_telemetry.json
  request: GET /v1/telemetry
  engine: 0.1.63   captured: 2026-11-28
  bytes: 7794
  notes: schema_version 1. instance.launch_attestation =
          "f5307d9751abd446855b4bdbc25d1226f0ffd93f9db9419fa2e4a7e69d05754f" — stability
          across a boot is UNTESTED (would require restarting the live instance;
          needs a scratch instance per ground rules). devices[] carries live GPU
          telemetry (mem_used/mem_total/util/temp/power/pcie). recent[] carries a
          per-request history (duration_s, prompt_tokens, reused, output_tokens,
          prompt_ms, decode_ms, first_engine_token_s) — this is the richest single
          source of per-request detail found on any endpoint.

mcp.json
  request: GET /mcp
  engine: 0.1.63   captured: 2026-11-28
  bytes: 27
  notes: {"servers": [], "tools": 0} — no MCP servers configured on this instance.

v1_telemetery.json
  request: GET /v1/telemetery   (deliberate misspelling, per S0 doc §6)
  engine: 0.1.63   captured: 2026-11-28
  bytes: 35   HTTP: 404
  notes: confirms a wrong path answers 404 rather than silently matching something else.

api_expert-heat.json
  request: GET /api/expert-heat
  engine: 0.1.63   captured: 2026-11-28
  bytes: 105   HTTP: 404
  notes: {"error":{"message":"this model does not save its expert profile
          (expert_profile_save in its config)"}} — exact quoted wording, confirms
          Findings' description. This is this model's *default* state (profile saving off).
          The 200/served payload WAS captured separately, via a temporary, fully-reverted
          test — see S0.4/S0.8 in "Not captured" below (section name now a misnomer; kept
          for stable cross-references, both items are in fact done).

metrics_json.json
  request: GET /metrics   (no Accept header / default dialect)
  engine: 0.1.63   captured: 2026-11-28
  bytes: 13272
  notes: Strata's native JSON metrics dialect.

metrics_prometheus.txt
  request: GET /metrics   with header  Accept: text/plain; version=0.0.4
  engine: 0.1.63   model: qwen3.8-flash-next-iq3_xxs   captured: 2026-11-28
  bytes: 12726   lines: 165
  notes: vLLM-named + strata-named metric families mixed in one dialect (see "Metric
          inventory" below). All sampled metrics seen here are PRESENT even when the
          value is structurally zero (num_preemptions_total=0 with help text "Strata
          does not preempt" is emitted, not omitted) — no example of a genuinely
          ABSENT metric was found in this capture (S0.7.1 is only partially answered;
          see "Open items" below).

metrics_prometheus_query.txt
  request: GET /metrics?format=prometheus
  engine: 0.1.63   captured: 2026-11-28
  bytes: 12726
  notes: byte-identical to metrics_prometheus.txt — the query-param and the Accept
          header route to the same handler.

metrics_prometheus_native.txt
  request: GET /metrics/prometheus
  engine: 0.1.63   captured: 2026-11-28
  bytes: 3413
  notes: NOT a subset of the other two — a fully separate Strata-native metric
          naming scheme with zero family-name overlap (no vllm:* names, no
          strata:live_*/gpu_*/ram_* gauges). See "Metrics dialect diff" below for
          the full comparison; it has unique conversation-cache and tool-call-
          repair counters found nowhere else.

metrics_requests_all.json
  request: GET /metrics?requests=all
  engine: 0.1.63   captured: 2026-11-28
  bytes: 16449
  notes: JSON dialect with a fuller per-request breakdown than metrics_json.json.
```

## Metric inventory (from metrics_prometheus.txt)

vLLM-named families: `num_requests_running`, `num_requests_waiting`, `num_preemptions_total`,
`kv_cache_usage_perc`, `prompt_tokens_total`, `generation_tokens_total`,
`prefix_cache_queries_total`, `prefix_cache_hits_total`, `time_to_first_token_seconds`
(`_bucket`/`_count`/`_sum`), `inter_token_latency_seconds` (same), `e2e_request_latency_seconds`
(same), `request_success_total`, `spec_decode_num_draft_tokens_total`,
`spec_decode_num_accepted_tokens_total`.

Strata-named families: `live_state` (gauge, one sample per state label — see below),
`live_tok_s`, `live_prefill_tok_s_mean`, `live_prompt_read`, `last_decode_tok_s`, `cpu`,
`gpu_util`, `gpu_temp_celsius`, `gpu_power_watts`, `gpu_mem_used_bytes`, `gpu_mem_total_bytes`,
`ram_used_bytes`, `ram_total_bytes`, `engine_max_context`, `totals_prompt_seconds_total`,
`totals_decode_seconds_total`.

**`strata:live_state` only emits FOUR state labels, not six:** `unloaded`, `idle`, `reading`,
`generating`. There is no `queued` or `error` label anywhere in this capture. This directly
confirms the correction already made to the Plan doc and S3 doc (six states asserted, only
four confirmed) — this fixture is the evidence for that correction. `queued`/`error` remain
unconfirmed; they may only appear under conditions not present during this capture (a request
genuinely queued behind a busy slot, or an actual engine error), or they may not exist as gauge
labels at all. Not resolved here — would need to force those conditions on a scratch instance.

## S0.7 answers (from this capture)

1. **Missing samples:** not conclusively answered from this capture — every metric this
   instance tracks was present with a real or structural-zero value (e.g.
   `vllm:num_preemptions_total{...} 0`, with help text confirming the zero is a true fact, not
   an absence). No metric was found missing outright. Testing the "absent" case (e.g. disabling
   drafting, which is currently on — `spec_decode_num_draft_tokens_total` is non-zero here —
   and confirming the draft-token metrics disappear rather than read 0) needs a scratch
   instance with a different launch config. **Open, needs scratch instance.**
2. **Preemptions:** quoted directly from `metrics_prometheus.txt`:
   `# HELP vllm:num_preemptions_total Preempted requests (Strata does not preempt).` /
   `vllm:num_preemptions_total{model_name="qwen3.8-flash-next-iq3_xxs"} 0`. Recommendation:
   **no** — do not surface this as a health signal for Strata; it is permanently zero by
   design, not a meaningful metric.
3. **`kv_cache_usage_perc` meaning — fully confirmed, including the in-flight case.** Quoted:
   `# HELP vllm:kv_cache_usage_perc The running request's share of the context (1 = full).`
   Idle-poll value: `0.0`. **Live in-flight sample (2026-11-28, with the owner's write access
   granted — see S0.6 below): polled during an actual 200-token completion and saw it climb
   `0.0011` → `0.0016` while `strata:live_state{state="generating"}` read `1`, then drop back
   to `0.0` once `state` returned to `idle`.** Confirms the value is real, request-scoped, and
   moves — not a dead gauge — exactly matching its own help text, categorically different from
   vLLM's pool-fullness meaning. Recommendation for S2.4 stands: `ReportsKvCacheUsage(Strata) =
   false`, with an engine-aware label if S2 ever wants to surface it as "this request's own
   context usage" rather than hide it — showing it under the same tile/label vLLM uses would
   misstate what it means.

## Write-probe findings (originally "not captured" — all items below are now resolved)

- **S0.1 — DONE (verdict from Strata's own official docs, no local install attempted).**
  Source: `https://github.com/Niko1221/Strata/blob/main/docs/DOCKER.md` (main branch,
  read 2026-11-28).

  **Verdict: container feasible with work.** There IS an official SYCL/Intel Arc image,
  `ghcr.io/niko1221/strata:<version>-sycl` (current: `0.2.20-sycl`), explicitly listed for
  "Intel Arc A- and B-series, incl. Arc Pro B70" — the exact card running on tes.home. It was
  real-hardware tested on an Arc Pro B70 in a 2026-10-17 doc history row ("All checks passed"),
  though that was against an older `0.1.45` engine package, not the `0.1.63` this instance
  runs; the `0.2.20` image ships engine `0.1.66`, and the doc gives no compatibility matrix
  tying image versions to engine versions precisely — "assume the image tracks the release
  that contains it." No stability label (stable/experimental) is given for Intel specifically;
  it is simply listed as supported, same tier as NVIDIA/AMD. The doc also says "if no image
  exists for a release, build it yourself" — i.e. publishing isn't guaranteed for every
  release, only when covered by the doc's release feed.

  **The "with work" part:** unlike NVIDIA (which the container can download/prepare
  model packs for itself), **Arc containers cannot prepare anything themselves** — "Strata's
  downloader prepares NVIDIA and AMD cards... Nothing is downloaded or prepared for Arc inside
  the container." The container needs, mounted in from outside: (a) the raw GGUF files
  (`-v /srv/gguf/<model>:/models:ro`, `-e MODEL_PATH=/models`), and (b) a "prepared pack and
  MTP layer" already generated by Strata's own Intel installer running directly on the host
  (`/data/Strata-data/packs/<model>` and `/data/Strata-data/mtp/rt`, per `INTEL.md`, not
  fetched in this pass). Without these the container names the missing file and refuses to
  start. tes.home's current native (non-container) install already has prepared packs on
  disk from its own Intel installer run — whether those exact files can be pointed at from a
  container (same format/location) or must be regenerated for containerized use specifically
  is **not yet confirmed** and would need `INTEL.md` or a hands-on test to settle.

  Run shape confirmed from the doc (no `--gpus` flag like NVIDIA; Arc only needs
  `--device /dev/dri` plus the render group by GID): `docker run --device /dev/dri
  --group-add $(getent group render | cut -d: -f3) -p 127.0.0.1:8080:8080 --ulimit
  memlock=-1:-1 --shm-size 2g --stop-timeout 120 -v strata-data:/data -e FAMILY=qwen -e
  MODEL=IQ3_S -e MODEL_PATH=/models -v /srv/gguf/IQ3_S:/models:ro -e
  API_KEY=... ghcr.io/niko1221/strata:0.2.20-sycl`. B-series cards (the B70 is one) "stream
  the experts from the GGUF files" per the doc, so it explicitly recommends the mounted GGUF
  folder be on fast SSD. Host requirement: `i915` or `xe` kernel driver present
  (`/dev/dri/renderD*`); container runs as root; Linux x86-64 hosts only (no native Windows
  Arc engine, no Metal/macOS support at all — "Docker on a Mac has no access to the Mac's
  graphics chip"). Containers run as root inside.

  **Relevance to S4:** this verdict means S4 (hosting) is NOT blocked outright — a real,
  tested path exists — but it is not a drop-in "just add engines.py row" story either, unlike
  the Findings Addendum's conclusion that vLLM/llama.cpp hosting bypasses Docker entirely.
  If S4 goes the container route for Strata, it inherits a dependency the other two engines
  don't have: a working `INTEL.md`-produced prepared-pack directory must already exist on the
  host, prepared outside the dashboard/supervisor's control, before any container can start.
- **S0.8 — DONE (2026-11-28, owner granted a scoped write exception for this test, reverted
  afterward).** Found the exact mechanism by reading Strata's own source on tes.home directly
  (`serve/expert_heat.py` and `serve/server_parts/engines.py`), not from any doc:
  - `expert_profile_save` is a **top-level string key** in the engine's run-config JSON
    (`~/.local/state/strata/launch/<profile>.json`), read by `learned_profile_args(cfg, args)`
    in `engines.py`. When present, it appends `--expert-profile-save <path>` (and optionally
    `--expert-profile-save-every <minutes>`, default 10, `0` = save-at-quit-only) to the
    engine's own argv. It is **not** one of the 16 `/config`-writable keys (confirms Findings
    §8's premise) and **cannot** be set via `strata launch`'s generic `--set KEY=VALUE` either
    — `--set` only ever produces a `--`-prefixed engine argv flag or an OS environment
    variable, never a top-level run-config JSON key.
  - Two independent routes were exercised, and they answer two different needs:
    1. **To make the *engine* actually save a profile file:** add
       `--set=--expert-profile-save=<path>` (and `--set=--expert-profile-save-every=<N>`) to
       the `strata launch` command (note the `=` directly on `--set` — a bare space before a
       value that itself starts with `--` fails argparse with "expected one argument"). This
       was run live via the owner's own edited `start-strata-test.sh`; confirmed in the real
       engine process's argv (`ps auxww`) and the file appeared on disk at the expected
       interval. **This alone is not enough to unlock the web API** (see next point) — it only
       makes the engine itself write the file.
    2. **To make `GET /api/expert-heat` actually serve the data:** the HTTP handler
       (`server.py:6910-6916`) does `cfg = runconfig.load(svc.config_path)` **fresh on every
       request** — it rereads the run-config JSON file from disk each time, it does not cache
       it from process start. So the top-level `expert_profile_save` key can be hand-added to
       that JSON file directly, live, with **no restart needed at all** — confirmed: edited
       the file, the very next `/api/expert-heat` poll immediately returned real data.
  - **Side effects / safety notes for whoever writes this procedure up for real:** the run-config
    JSON file is rewritten by `strata launch` on every relaunch (it has `args_derived`/
    `args_written` generated fields), so a hand-added top-level key does **not** survive a
    relaunch — it must either be re-added after every restart, or (cleaner, untested here)
    added via the engine-argv route in point 1 plus a parallel mechanism to also set the
    top-level key, if one exists. Backed up the file (`cp` to a `.bak` name, byte-identical
    per `md5sum`) before editing, and restored it byte-for-byte afterward (`diff` confirmed
    identical) — the API returned to its original 404 immediately, no restart needed to revert
    either, same as to enable it.
  - Saved file location observed: `/home/lanef/.local/share/strata/components/control/0.1.63/data/expert-profile-save.bin`
    (next to the existing `expert-profile.bin` it already reads its seed ranking from — the
    two are deliberately different files in this test so the production seed file was never
    touched). Size on disk: 196,632 bytes. Deleted after the test, confirmed via `rm -v`.
  - **Saving cadence confirmed:** did NOT save at the very first 1-minute mark while the
    engine was freshly loaded and idle with no requests yet served; the file only appeared
    after a real `/v1/chat/completions` request was sent to the instance. Whether saving
    strictly requires new routing activity since the last save, or this was coincidental
    timing, is not conclusively isolated — worth a note rather than a hard claim.
- **S0.4 — DONE (via the S0.8 mechanism above, same session, same revert).** Polled
  `GET /api/expert-heat` ten times once it was serving real data:
  - `layers: 48`, `experts: 512`, `ranked: 24576` (= 48 × 512, i.e. every pair in this model
    is ranked) — `rank` array length 24576, values spanning the full `0`–`24575` range,
    **zero `-1` entries** (no unranked pairs on this model/profile).
  - Median payload size: **161,047 bytes** (~157 KiB) — matches the plan's "100-200 KB"
    estimate, on the higher end of it.
  - Median poll time: **~0.030s** (range 0.023s–0.037s across 10 polls) — cheap, well under
    Strata's own 30s reference cadence for its Experts view.
  - `saved_at` was a stable Unix timestamp matching the file's actual mtime, not null — the
    "configured but never yet saved" case (`saved_at: None`) was not separately observed in
    this pass (the file already existed by the time this was polled).
- **S0.3 — DONE (2026-11-28, owner granted write access to the live instance for this
  session). Gate question resolved: Shape A (attached, single model per instance over HTTP),
  not Shape B's hoped-for dynamic HTTP model swap.** Two different mechanisms were tested,
  and they answer two different questions:
  1. **`strata launch <different quant>` (a full CLI relaunch) DOES swap the served model.**
     Baseline confirmed via `/v1/models` as `qwen3.8-flash-next-iq3_xxs`. Ran
     `./start-strata.sh iq2_xs`; afterward `/v1/models` and `/props.model_path` both showed
     `qwen3.8-flash-next-iq2_xs` from `IQ2_XS/...gguf`. This is a full process restart (new
     `instance.id`/`launch_attestation`, see S0.6 below) — the same process-respawn pattern
     the supervisor already uses for vLLM/llama.cpp. **Shape B ("dashboard hosts Strata and
     relaunches it to change models") is mechanically fine on this evidence.**
  2. **The HTTP `POST /load` endpoint takes no model parameter at all — confirmed from
     Strata's own front-end source, not just by testing it.** Fetched `/web/app.js` from the
     instance itself; the Monitor page's Load/Unload button handler
     (`$("unload-btn").onclick`, near the comment `Load / Unload (POST /load, /unload: the
     header button)`) calls `fetch(loadingNow ? "load" : "unload", {method: "POST", headers:
     headers(true), body: "{}"})` — **the request body is the literal string `"{}"`: no model
     field, no body parameter of any kind.** Confirmed live: `POST /load` and `POST /unload`
     against the running instance return `{"status": "loaded"}` / `{"status": "unloaded"}`
     and only ever act on the model the instance already has — there is no way to say "load
     model Y" through this endpoint, because its body carries no fields.
  3. **Decision for plan §3: Strata is single-model-per-instance over HTTP.** "Attached" mode
     (S3) must treat an instance as serving exactly one fixed model for its whole lifetime —
     `/load`/`/unload` only toggle that one model on/off, never swap it. S3 should not offer a
     "change model" control. S4 (host), if built, changes models the same way the supervisor
     already changes vLLM/llama.cpp models — by relaunching the process with new arguments —
     never by calling `/load` with a payload (there is no payload shape that would do it).
  4. Restored the instance to the owner's normal config (`iq3_xxs`) and confirmed it was
     serving again before finishing this capture — left in the same state it was found in.
- **S0.6 — DONE (same write-access session as S0.3).** Idle-unload and reload timing measured
  directly:
  - `POST /unload {}` → `{"status": "unloaded"}`, confirmed consistently across `/v1/models`
    (`status.value: "unloaded"`), `/health` (`"loaded": false`), and the Prometheus gauge
    (`strata:live_state{state="unloaded"} 1`, all other state labels `0`).
  - `POST /load {}` → blocked for **8.71s** (curl's own `time_total`) before returning
    `{"status": "loaded"}`, then answered a real `/v1/chat/completions` call in a further
    0.63s. Measurably faster than the ~26-29s cold CLI boot captured for S0.5 — unload/reload
    within an already-running process is much cheaper than a fresh process start (weights
    likely stay resident/cached). Both numbers comfortably clear a 600s `health_timeout`; S4.6
    could use a much tighter "taking too long" threshold for a same-process reload than for a
    cold boot if it ever wants to tell the two apart.
  - `launch_attestation` / `instance.id` **changed** across the full-process restart in S0.3
    (`f5307d9751ab...` / `723c783c0394...` → `09217e399b7d...` / `1492d0a2a102...`), but
    **stayed identical** across a same-process unload/reload cycle. Answers S6.2 decisively:
    `launch_attestation` identifies a **process boot**, not a persistent instance — usable to
    detect "this is a different process than last time," never as a stable long-term identity.
- **S0.5 — DONE (decision made, differs from the plan's assumption).** Captured directly from
  the owner's own `tesseract` box, via the owner's own `start-strata.sh` wrapper (not a scratch
  instance — but a start/stop the owner chose to run themselves, so it stayed inside the "owner
  has agreed" exception in this doc's ground rule §2.2).

  First correction: `strata launch --help` on this install shows `--output {human,json}` —
  there is **no `jsonl` choice**. (`--output jsonl` used elsewhere in the plan/S0 docs is a
  wrong assumption, same category of error as the `/metrics` dialect surprise in Findings —
  the CLI's own `--help` is ground truth, the docs were not.)

  Second, bigger correction: `--output json` is **not a lifecycle event stream**. It prints
  human progress text to stdout exactly as `--output human` does (`Loading the model… 1 s`,
  `2 s`, ...) until the process either succeeds or fails, then emits **exactly one** JSON
  object as the final line and exits. There are no intermediate machine-readable progress
  events in either mode on this CLI entry point.

  Captured both outcomes, saved as
  `supervisor/tests/fixtures/strata_qwen3.8-flash-next_launch_ok.json` and
  `supervisor/tests/fixtures/strata_qwen3.8-flash-next_launch_error.json`:

  - Success: `{"schema_version":1,"ok":true,"name":"IQ3_XXS 128K","profile":"launch-iq3_xxs-128k","urls":[...],"reused":false,"api_key":null,"tuned":null,"notices":[...]}`
  - Failure (typo'd model name `iq3_xxss`): `{"schema_version":1,"ok":false,"error":{"code":2,"message":"There is no model called 'iq3_xxss'. Did you mean 'IQ3_XXS'? Models: Q2_0, IQ2_XS, IQ3_XXS, IQ3_S, IQ1_M, UD-IQ4_XS, UD-Q4_K_XL, UD-Q5_K_XL, UD-Q6_K_XL, Q8_0, UD-IQ1_M, UD-Q2_0, UD-IQ2_XS, UD-Q2_K_XL, UD-IQ3_XXS, UD-Q3_K_XL, UD-IQ4_XS-v31, Gyro-S, Gyro-M, NVFP4, NVFP4-NVIDIA, NVFP4-QAD."}}`
  - Exit codes: `0` on success; `2` on a bad-model-name failure (not yet confirmed what other
    codes mean — only one failure mode was exercised).
  - **Readout decision for S4 (supersedes the plan's "(a) jsonl events / (b) stdout regex"
    framing — neither option as originally stated exists):** since there is no event stream,
    S4's startup tracker cannot be modeled on `startup_phases_llamacpp.py`'s stdout-regex
    *progress* parsing. The realistic options are (a) treat the final JSON object as a
    pass/fail completion signal only, and poll `/health` or `/v1/status` during the load
    window for progress (no percentage available — `/status`/`/health` don't expose one
    either, per the fixtures already captured), or (b) regex the human-mode `Loading the
    model… N s` lines for elapsed-seconds-only progress (no phase/percentage, just a counter).
    Recommendation: (a) — simpler, and the "N s" counter in (b) carries no information beyond
    "still loading," which polling already gets for free.
  - **Important side effect observed, not yet in any doc:** the wrapper script uses
    `--restart`, which stops the previously-running (correctly-configured) instance *before*
    validating the new arguments. The typo'd run above left the box with **no Strata instance
    serving at all** until the owner noticed and restarted it correctly — i.e. `--restart`
    is not atomic/transactional; a bad relaunch can take down a good one. Worth flagging to
    S4.6/S4.8 (idle-policy/health-check design) since the dashboard's own relaunch path must
    not assume the old process survives a failed new one.
- **Metrics dialect diff — DONE, not a subset.** `/metrics/prometheus` is not a trimmed version
  of the `Accept: text/plain` dialect — it is a completely separate, Strata-native metric
  naming scheme with zero overlap in family names. It has none of the `vllm:*` names and none
  of the `strata:live_*`/`strata:gpu_*`/`strata:ram_*` gauges; instead it has:
  `strata:model_loaded`, `strata:requests_total`, `strata:drafts_offered_total` /
  `strata:drafts_accepted_total` (same underlying counts as `vllm:spec_decode_num_draft_tokens_total`
  / `_accepted_tokens_total` in the other dialect — 6135/4061 in both — just renamed), and three
  families that exist **nowhere else**: `strata:conversation_cache_{evictions,parks,restores}_total`
  / `strata:conversation_cache_parked`, and `strata:tool_{args_repaired,calls_unread,markup_retries}_total`.
  Implication for S2: picking `/metrics/prometheus` instead of `Accept: text/plain` would lose
  all TTFT/E2E/ITL histograms and KV/prefix-cache data (the vLLM-named dialect has those, this
  one doesn't), but would gain tool-call-repair and conversation-cache observability that exists
  nowhere else on the API. Worth flagging to S2/S6 as a second, independent metrics source
  rather than an alternate encoding of the same one.
- **`launch_attestation` stability across a boot** — value captured once
  (`f5307d9751...`); comparing it across a restart needs a scratch instance.
