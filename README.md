# vLLM Dashboard

[![Docker Hub](https://img.shields.io/docker/v/lanedfritz/vllm-dashboard?sort=semver)](https://hub.docker.com/r/lanedfritz/vllm-dashboard)

A self-hosted dashboard for monitoring and controlling one or more
[vLLM](https://github.com/vllm-project/vllm),
[llama.cpp](https://github.com/ggml-org/llama.cpp),
[Strata](https://github.com/Niko1221/Strata), or
[Xenithium](https://github.com/Niluthon/Xenithium) inference servers on your
own network — live metrics, historical usage, a curated model/recipe
catalog, one-click model swapping with a live progress view, and a
transparent OpenAI-compatible proxy in front of it all.

Think of it as **llama-swap, but with a UI**: a stable `/v1` endpoint that your
tools (OpenWebUI, LibreChat, opencode, any OpenAI SDK client) talk to
directly, while the dashboard handles swapping the actual model process to
whatever was requested.

> **GPU support:** live-tested end-to-end on both **Intel** (`intel/llm-scaler-vllm`,
> raw `/dev/dri`) and **NVIDIA** (RTX 3060, Container Toolkit, GPU reservation)
> hosts, vLLM and llama.cpp both. Process lifecycle, health checks, and the
> proxy are vendor-agnostic. **Strata support is experimental** — live-tested
> only on a single Intel Arc Pro B70 host, GGUF models only; see
> [Strata hosts](#strata-hosts). **Xenithium support is Intel Arc only** and
> works differently from every other engine here — read
> [Xenithium hosts](#xenithium-hosts) before trying it, especially the part
> about Xenithium needing to already be running.

## Architecture

This image is **one piece of a small stack**, not a single-container app:

```
 ┌──────────────┐        ┌──────────────┐        ┌─────────────────────┐
 │  PostgreSQL  │◄──────►│  Dashboard   │◄──────►│  Supervisor (per     │
 │ (this repo's │        │ (this image) │  HTTP  │  GPU host)           │
 │  own data)   │        │              │        │  manages the vLLM    │
 └──────────────┘        └──────────────┘        │  process directly    │
                                 ▲                └─────────────────────┘
                                 │ OpenAI-compatible clients
                          /proxy/<slug>/v1
```

- **Dashboard** (this image) — the web UI, Postgres-backed state (servers,
  models, recipes, metrics history), and the proxy. This is the only piece
  published to Docker Hub.
- **Supervisor** — a small Python sidecar that runs *alongside* the inference
  engine on each GPU machine, starting/stopping/health-checking its process on
  the dashboard's behalf. Each instance picks its engine (vLLM, llama.cpp,
  Strata, or Xenithium) per recipe. It's built, not pulled: the Compose stack
  below builds it from this repo's `supervisor/` directory, layered onto
  whatever base image matches your hardware and engine (`supervisor/Dockerfile`
  for vLLM, `supervisor/Dockerfile.llamacpp` for llama.cpp,
  `supervisor/Dockerfile.strata` for Strata, `supervisor/Dockerfile.xenithium`
  for Xenithium). `docker compose up -d --build` handles the clone and build;
  no separate image needed. Its admin API binds to loopback only, so the
  dashboard reaches it over `127.0.0.1` on a shared network namespace
  (`network_mode: host`) rather than any token/network-exposed auth.
  **Xenithium's supervisor is the one exception**: it never starts or stops
  the actual engine process itself — see [Xenithium hosts](#xenithium-hosts).
- **Visualizer plugin** (vLLM supervisor image only) — a vLLM plugin that
  loads itself, serving a small activity summary on loopback port `9998`; the
  dashboard connects only while the Neuron map is open. Nothing to deploy
  separately. **vLLM only** — llama.cpp has no equivalent plugin mechanism
  (see [Engine differences](#engine-differences)), so it shows no Neuron map.
- **Postgres** — metrics history, server/model/recipe config, accounts.

If you just want live metrics/history for a vLLM, llama.cpp, or Ollama server
that's already running somewhere, you don't need a supervisor at all — add it
as a monitoring-only source and skip straight to the proxy. Model swapping,
idle-unload, and restore-on-boot all require that source's supervisor.

### Engine differences

Both engines share the same recipe catalog, swap ceremony, proxy, and
history, but a few things only work on one of them:

| Capability | vLLM | llama.cpp |
|---|---|---|
| Live throughput / KV cache % | Prometheus `/metrics` scrape | read from each request's own streamed `timings` object (no scrape race, see below) |
| Neuron map (live per-layer activation view) | yes | no — llama.cpp has no runtime plugin hook equivalent to vLLM's; it would require a patched/forked `llama-server` build (researched, not pursued — see the project's internal notes) |
| GPU offload control | `--gpu-memory-utilization` and friends | `--gpu-layers` (**All** / **CPU only** / a specific layer count via Extra args) |

llama.cpp's live metrics deliberately skip its `/metrics` token counters:
`llama-server` is effectively single-threaded while streaming, so a scrape
mid-generation can queue behind it and read back an inflated tok/s next time.
Instead, the proxy sets `timings_per_token` on every request and reads
throughput/KV% straight from each streamed chunk — the engine's own live
numbers, not a sampled approximation.

**Strata** is a third engine option, documented separately below (see
[Strata hosts](#strata-hosts)) rather than added to the table above. It
answers its own Prometheus-format `/metrics` (scraped the same way vLLM's
is), plus `/v1/status` and `/props` for VRAM/loaded-model/catalog info — but
it has no Neuron map, and GPU offload isn't a dial at all (Strata manages
VRAM and KV placement itself; see its `Context`/`Drafting`/KV-cache fields
in the [example recipe](#example-strata-recipe) instead).

## Features

- **Live monitoring** — requests running/waiting, KV cache usage, throughput,
  latency (TTFT/ITL/E2E); scraped from vLLM's Prometheus `/metrics`, or read
  live from llama.cpp's own per-request streaming timings (see
  [Engine differences](#engine-differences)) — with 30-day history and hourly
  rollups either way.
- **Model-driven swap** — a curated, typed catalog of engine launch options
  per recipe (vLLM: context length, GPU memory utilization, dtype, and the
  rest of vLLM's flags; llama.cpp: context size, GPU layer offload, and the
  rest of `llama-server`'s flags) instead of free-text CLI strings, with a
  live step-by-step progress view and log tail while a swap is in flight.
- **Transparent OpenAI-compatible proxy** — point any client at
  `/proxy/<slug>/v1`; `/v1/models` answers with the full registered catalog
  for that source, not just whatever's currently loaded.
- **Restore last known good model on boot** — a per-instance toggle; if the
  supervisor's container restarts, it replays the last model that reached a
  healthy state (never a run that crashed or failed).
- **Live traffic view** — watch requests, reasoning, and streamed responses
  go through the proxy in real time.
- **Neuron map** — an Overview section showing, live, which parts of the
  model respond most to each word, fed by a small vLLM plugin inside the
  supervisor image. Hidden by default, dormant until opened; switch it on/off
  without a restart (waits for a request boundary, so an answer is never cut
  mid-stream), pick from 16 palettes, choose a cell gap. No measurable speed
  impact on an Intel Arc GPU — see
  [`supervisor/vllm-visualizer`](supervisor/vllm-visualizer/README.md).
- **Live container logs** — stream a backend container's stdout/stderr in the
  UI.
- **Multi-instance** — any number of servers and vLLM instances, each with
  its own metrics, model registry, and recipes.

## Quick start

```bash
docker run -d \
  --name vllm-dashboard \
  -p 8080:8080 \
  -e ConnectionStrings__DefaultConnection="Host=<your-postgres-host>;Port=5432;Database=dashboard;Username=dashboard;Password=dashboard" \
  -e DATAPROTECTION_KEYS_DIR=/data/dataprotection \
  -v vllm-dashboard-data:/data \
  lanedfritz/vllm-dashboard:latest
```

You'll need a PostgreSQL database reachable from the container — see the
Compose example below for a complete self-contained setup, including
Postgres. `ASPNETCORE_ENVIRONMENT=Production` is already baked into the
image's default env, so you don't need to set it yourself.

Open `http://<host>:8080`, register the first account (it becomes the admin
automatically), then from **Servers**, register the machine running vLLM and
its supervisor (see below) — or just add a monitoring-only source if you
don't need swapping.

## Docker Compose

This is the complete stack — Postgres, the dashboard (pulled from Docker
Hub), and a supervisor (built on your own machine from this repo, layered
onto whatever vLLM image matches your GPU). `docker compose up -d --build`
is all it takes; Compose clones `supervisor/` from GitHub and builds it for
you, no manual steps:

```yaml
services:
  postgres:
    image: postgres:16
    restart: unless-stopped
    environment:
      POSTGRES_DB: dashboard
      POSTGRES_USER: dashboard
      POSTGRES_PASSWORD: dashboard
    volumes:
      - pgdata:/var/lib/postgresql/data
    healthcheck:
      test: ["CMD-SHELL", "pg_isready -U dashboard -d dashboard"]
      interval: 5s
      timeout: 5s
      retries: 10
    # Dashboard uses network_mode: host below, so it reaches Postgres via the
    # host, not the Compose network. Bound to loopback, not your LAN.
    ports:
      - "127.0.0.1:5432:5432"

  dashboard:
    image: lanedfritz/vllm-dashboard:latest
    # Re-pull on every `up` so a stale cached `latest` can't give you an old UI.
    pull_policy: always
    restart: unless-stopped
    depends_on:
      postgres:
        condition: service_healthy
    # Needed to reach the supervisor's loopback-only admin API (see below).
    # Drop this and use `ports:` below instead for monitoring-only sources.
    network_mode: host
    environment:
      ConnectionStrings__DefaultConnection: "Host=127.0.0.1;Port=5432;Database=dashboard;Username=dashboard;Password=dashboard"
      Kestrel__Endpoints__Http__Url: "http://+:8080"
      DATAPROTECTION_KEYS_DIR: /data/dataprotection
      # Must match the supervisor's model mount (same host path both sides)
      # for the folder picker to browse real paths; omit to fall back to text.
      MODELS_BROWSE_ROOT: /models
      # Only needed if the plugin uses a token or is reached over the LAN
      # (see "Neuron map plugin" below).
      # Visualizer__Token: "<same value as the supervisor's VIS_TOKEN>"
    # ports:
    #   - "8080:8080"   # only needed if NOT using network_mode: host above
    volumes:
      - dataprotection:/data
      - /path/to/your/hf-models:/models:ro

  supervisor:
    build:
      # Builds from this repo's supervisor/ subdirectory, no local clone needed.
      # Swap #main for a tagged release to pin a version instead of the branch.
      context: https://github.com/lanefritzel/vLLM-dashboard.git#main:supervisor
      # dockerfile: Dockerfile.llamacpp   # llama.cpp instead of vLLM -- see "llama.cpp hosts" below
      args:
        # Must match your actual GPU host's vLLM image/vendor.
        BASE_IMAGE: intel/llm-scaler-vllm:0.26.0-b2
    restart: unless-stopped
    network_mode: host
    devices:
      - /dev/dri          # Intel/AMD passthrough; NVIDIA: use the reservation below instead.
    volumes:
      # Read-write (Download model writes here); same host path as the
      # dashboard's read-only mount above.
      - /path/to/your/hf-models:/models
      - supervisor-state:/state
    ipc: host
    privileged: true
    environment:
      ADMIN_PORT: "18001"
      DASHBOARD_EVENT_URL: "http://127.0.0.1:8080/internal/supervisor-events"
      # Neuron map plugin: on by default, idle until Overview is open; no
      # change needed here.
      # VIS_ENABLED: "0"              # uncomment to disable for this server
      # VIS_BIND: "0.0.0.0"           # if reached over the LAN, not loopback
      # VIS_TOKEN: "<shared-secret>"  # and set Visualizer__Token on the dashboard

volumes:
  pgdata:
  dataprotection:
  supervisor-state:
```

### NVIDIA hosts

Three changes to the `supervisor` service (needs the NVIDIA Container
Toolkit) — a diff against the main example's full service, not a standalone
block: keep `restart`, `network_mode`, `ipc`, `privileged`, `volumes`, and
`environment` from there; only this changes:

```yaml
  supervisor:
    build:
      context: https://github.com/lanefritzel/vLLM-dashboard.git#main:supervisor
      args:
        BASE_IMAGE: vllm/vllm-openai:v0.33.0     # instead of intel/llm-scaler-vllm
    # remove the `devices: - /dev/dri` block and add:
    deploy:
      resources:
        reservations:
          devices:
            - driver: nvidia
              count: all
              capabilities: [gpu]
```

Everything else (dashboard, Postgres, the rest of the supervisor service) is
the same. The supervisor detects the GPU vendor at start-up, and the neuron
map plugin works on both.

Change `POSTGRES_PASSWORD` (and the matching password in the connection
string) before running this anywhere other than a trusted home network.

Once it's up, register the supervisor on the dashboard's **Servers** page
with `http://127.0.0.1:18001` (or whatever `ADMIN_PORT` you set) as the
Supervisor URL, and use **Test connection** to confirm it's reachable. If
you're only adding monitoring-only sources, you can drop the `supervisor`
service entirely and the `network_mode: host` lines above — a plain
`ports: ["8080:8080"]` mapping on the dashboard is enough.

### llama.cpp hosts

A server can run llama.cpp instead of vLLM — the dashboard talks to both the
same way, through its own supervisor. **llama.cpp's supervisor needs less**:
no `ipc: host` or `privileged: true` (a vLLM/CUDA IPC requirement, not a
llama.cpp one) — live-verified end to end (swap, recipe, live metrics) on an
NVIDIA RTX 3060. Unlike the NVIDIA diff above, this **replaces** the whole
`supervisor` service, since so much changes between engines:

```yaml
  supervisor:
    build:
      context: https://github.com/lanefritzel/vLLM-dashboard.git#main:supervisor
      dockerfile: Dockerfile.llamacpp
      args:
        # Pin by digest, not the floating `:server` tag -- bump deliberately.
        BASE_IMAGE: ghcr.io/ggml-org/llama.cpp@sha256:<current server digest>
    restart: unless-stopped
    network_mode: host
    deploy:
      resources:
        reservations:
          devices:
            - driver: nvidia
              count: all
              capabilities: [gpu]
    volumes:
      - /path/to/your/hf-models:/models
      - supervisor-state:/state
    environment:
      ADMIN_PORT: "18001"
      DASHBOARD_EVENT_URL: "http://127.0.0.1:8080/internal/supervisor-events"
```

On Intel/AMD instead of NVIDIA, swap the `deploy.resources.reservations`
block for `devices: ["/dev/dri"]`, same as the main example's `supervisor`
block — everything else above is engine-specific, not GPU-vendor-specific.

Postgres and the `dashboard` service are unchanged from the main example.
When you create a recipe for an instance on this server, pick **llama.cpp**
as its engine — the recipe editor, Help page, and Playground all adapt to
show that engine's own fields (context size, GPU layer offload) instead of
vLLM's. There's no Neuron map for llama.cpp instances — see
[Engine differences](#engine-differences).

### Strata hosts

[Strata](https://github.com/Niko1221/Strata) is a third engine option,
GGUF-focused with its own built-in speculative decoding (MTP). **Experimental**
— live-tested on a single Intel Arc Pro B70 host only; the points below are
real, open caveats, not boilerplate:

- The base image is pinned by tag (`ghcr.io/niko1221/strata:0.2.28-sycl`), not
  by digest like the NVIDIA and llama.cpp bases are — re-verify the engine
  version this tag maps to before moving off it (`supervisor/Dockerfile.strata`
  has the full version-compatibility history; several tags in between ship a
  broken engine binary on this card).
- Stop behavior is unconfirmed: Strata's own stock container entrypoint traps
  `SIGTERM` to run `strata launch --stop`, a distinct call it says is needed to
  release GPU memory cleanly. This image replaces that entrypoint with the
  same plain `SIGTERM`-then-`SIGKILL` every other engine uses, which has not
  been measured against the stock image's own stop path for VRAM left behind.
- Only `--context`, `--drafting`, and MTP fallback (`--mtp`) are modeled as
  typed recipe fields today. `--kv` (KV cache format), `--access`,
  `--parallel`, and `--vision` are real `strata launch` flags with no
  dedicated UI field yet — set them through **Extra args**, same escape hatch
  vLLM/llama.cpp recipes already use for flags without a typed field. Strata's
  own default for `--access` is loopback-only (`local`), so a recipe that
  needs LAN access must set `access` = `lan` explicitly.
- No `--parallel` is set by default, so concurrent requests queue rather than
  run side by side — fine for single-user use, worth knowing before pointing
  multiple clients at the same instance.

```yaml
  supervisor:
    build:
      context: https://github.com/lanefritzel/vLLM-dashboard.git#main:supervisor
      dockerfile: Dockerfile.strata
    restart: unless-stopped
    network_mode: host
    devices:
      - /dev/dri
    volumes:
      - /path/to/your/gguf-models:/models
      - supervisor-state:/state
    environment:
      ADMIN_PORT: "18001"
      DASHBOARD_EVENT_URL: "http://127.0.0.1:8080/internal/supervisor-events"
```

Pick **Strata** as the engine when creating a recipe for an instance on this
server — the recipe editor adapts to Strata's own dial set (model alias,
sampling, context, drafting, lifecycle/idle-unload). See
[example Strata recipe](#example-strata-recipe) below for a real working
config, including the Extra args needed to fill the gaps above.

### Xenithium hosts

[Xenithium](https://github.com/Niluthon/Xenithium) is a fourth engine option,
and it works differently enough from vLLM, llama.cpp, and Strata that it's
worth reading this whole section before adding one, even if you're used to
the other three.

**Xenithium must already be installed and running on its host before you do
anything here.** Unlike the other engines, this dashboard does not build,
install, start, or stop the Xenithium engine itself — it never touches the
GPU for Xenithium at all. Xenithium ships its own web console, and that
console is what actually launches and manages the model-serving process on
its own host. The dashboard's "supervisor" for Xenithium is just a thin
client of that console's own HTTP API: it signs in, tells the console which
settings to use and when to restart, and reads back status — nothing more.
If the console isn't already running and reachable, there is nothing for
this dashboard to connect to, full stop. See Xenithium's own repository for
how to install and start it; that part is entirely outside this project.

**Intel Arc GPUs only.** Xenithium's own engine is built for Intel's Arc
cards; it is not an NVIDIA/AMD option here.

Because the Xenithium supervisor never spawns a process or touches the GPU,
its Compose service looks noticeably smaller than every other engine's —
no `/dev/dri` device, no `ipc: host`, no `privileged: true`, and no models
volume (the console already knows where its own models live):

```yaml
  supervisor-xenithium:
    build:
      context: https://github.com/lanefritzel/vLLM-dashboard.git#main:supervisor
      dockerfile: Dockerfile.xenithium
    restart: unless-stopped
    # Only needed so this container's 127.0.0.1 is the same loopback the
    # console binds to, if the console also runs host-networked on this
    # machine. If the console lives somewhere else, point XEN_CONSOLE_URL
    # at it directly instead and this can come off.
    network_mode: host
    volumes:
      - supervisor-xenithium-state:/state
    environment:
      ADMIN_PORT: "18004"
      DASHBOARD_EVENT_URL: "http://127.0.0.1:8080/internal/supervisor-events"
      # Where the already-running Xenithium console answers its own API —
      # not the model's own serving port, the console's control port.
      XEN_CONSOLE_URL: "http://127.0.0.1:8800"
      # The console's own sign-in secret. On the Xenithium host, this lives
      # in its config/console.env (key XEN_CONSOLE_TOKEN) -- its own
      # scripts/console.sh token prints it directly, or read the file
      # yourself. A wrong or rotated token here shows up in the dashboard
      # as a clear "console token" failure on your next swap, with the
      # exact fix spelled out in the UI -- it isn't a silent failure.
      XEN_CONSOLE_TOKEN: "<the console's own token>"

volumes:
  supervisor-xenithium-state:
```

Pick **Xenithium** as the engine when creating a recipe for an instance on
this server. The recipe editor adapts to Xenithium's own dial set: served
name, context length, concurrent slots, KV cache pool size and format,
tensor-parallel card count, and image input on/off — plus a collapsible view
of every other setting the console itself exposes, for anything without its
own dedicated field yet.

**How a Xenithium recipe actually behaves is the one thing worth slowing
down for, if you're coming from vLLM/llama.cpp/Strata.** With those engines,
a recipe is the complete launch command — every field matters, every time.
Xenithium is different: its console already has its own saved configuration
for each model, independent of this dashboard. A Xenithium recipe only
**overrides** the handful of dials you actually fill in:

- Leave a dial blank (shown as "engine default" in the recipe editor) and
  it's simply never sent to the console — whatever that model is already
  configured with on the console's own side keeps being used, unchanged.
- Fill in a dial — say, context length — and only that one setting gets
  pushed to the console before the swap; everything else the console already
  has configured is left exactly as it was.

This means a brand-new recipe with every field left blank is a safe,
practical way to test the connection: swapping to it stops whatever is
currently being served and starts it right back up with the console's own
existing settings, with nothing actually changed. That's a real, useful
no-op — not a trick — and a good first swap to try on a new Xenithium
instance before you start overriding things.

One more thing worth knowing up front, because it's easy to miss: **a
Xenithium swap always stops whatever that instance is currently serving,**
exactly like any other engine's swap. If the instance already had a model
loaded and answering requests outside this dashboard's knowledge, swapping
to a recipe here will stop that running session.

See [example Xenithium recipe](#example-xenithium-recipe) below for a real
working config.

## Configuration

| Variable | Required | Description |
|---|---|---|
| `ConnectionStrings__DefaultConnection` (or `DB_CONNECTION`) | yes | PostgreSQL connection string. |
| `Kestrel__Endpoints__Http__Url` | no | Defaults to `http://+:8080` inside the image. |
| `DATAPROTECTION_KEYS_DIR` | recommended | Directory (on the `/data` volume) for ASP.NET Core Data Protection keys — without a persistent volume here, every container restart invalidates existing login sessions. |
| `MODELS_BROWSE_ROOT` | no | Host models directory mounted into the container (default `/models`), used to offer a navigable folder picker when adding a server or a local model. Falls back to a free-text field if nothing's mounted there. |
| `Visualizer__Port` | no | Port the neuron-map plugin listens on (default `9998`). |
| `Visualizer__Token` | no | Shared secret, if the plugin was started with `VIS_TOKEN`. Sent as a Bearer header. |
| `Visualizer__HostOverride` | no | Reach the plugin on this host instead of the instance's own host. Rarely needed. |

Everything else — servers, instances, models, recipes, metrics retention — is
configured at runtime from the UI, not via environment variables.

### Neuron map plugin

The supervisor image installs a vLLM plugin (`supervisor/vllm-visualizer`) and
sets `VIS_ENABLED=1`, so the Overview **Neuron map** works with no extra
configuration on the standard host-network stack. These variables go on the
**supervisor** service (vLLM inherits them):

| Variable | Default | Description |
|---|---|---|
| `VIS_ENABLED` | `1` (set by the image) | `0` turns the plugin off for that server. It is only read when vLLM starts. For a switch that needs no restart, use **Plugin on/off** in the Neuron map section. |
| `VIS_BIND` | `127.0.0.1` | Address the plugin listens on. Use `0.0.0.0` only if the dashboard reaches vLLM over the LAN, and set `VIS_TOKEN` too. |
| `VIS_PORT` | `9998` | Plugin port (match `Visualizer__Port` on the dashboard). |
| `VIS_TOKEN` | unset | Require `Authorization: Bearer <token>` (or `?token=`) on every request. |
| `VIS_EVERY` | `2` | Record every Nth model step. `1` is smoothest (about 1.4% slower measured); higher is lighter. |
| `VIS_IDLE_GAP` | `0.6` | Seconds with no model step that count as "no request in flight" (used by a graceful off). |
| `VIS_PREFILL_MIN` | `32` | A step with at least this many tokens counts as a new prompt arriving (used by a graceful on). |

**The neuron map needs "Enforce eager" on.** The plugin reads layers via Python
forward hooks, which don't run inside a captured CUDA graph, so eager-off
recipes show a blank map (the model still answers normally). Set
`VIS_ENABLED=0` on CUDA-graph recipes and keep a separate eager recipe for
watching the map. See [Eager mode vs CUDA graphs](#eager-mode-vs-cuda-graphs).

Less common tuning (`VIS_BUCKET`, `VIS_ARM_TTL`, `VIS_MAX_STREAMS`,
`VIS_MAX_ERRORS`) is documented in the plugin's own README. The plugin only
reads numbers vLLM already computes, never changes a response, and switches
itself off after repeated errors, so vLLM keeps serving either way.

## Ports and volumes

- **Port `8080`** — the web UI and the `/proxy/<slug>/v1/...` API endpoint.
  (Port `8445` is also exposed for optional HTTPS — see `Kestrel__Endpoints__Https__*`
  env vars if you want to terminate TLS here instead of in front of it.)
- **Port `9998`** — the neuron-map plugin, inside the supervisor/vLLM host. It
  listens on loopback only by default and is never published; the dashboard
  reads it over the shared host network.
- **Volume at `/data`** — Data Protection keys (`/data/dataprotection`). Mount
  this as a named volume or bind mount so login sessions survive container
  restarts.

## Using the proxy

Every registered server/instance gets a stable OpenAI-compatible proxy
endpoint at:

```
http://<host>:8080/proxy/<slug>/v1
```

Point any OpenAI-compatible client (LibreChat, OpenWebUI, opencode, a raw SDK)
at that URL instead of the backend directly. A request for a different model
than what's running triggers a swap first, then forwards — the client never
knows. `/v1/models` on the same endpoint returns the full registered catalog,
not just what's loaded, so auto-discovery (e.g. LibreChat's `fetch: true`)
picks it up automatically.

## Getting started: the three steps

1. **Servers** — register the machine (label, GPU info, models directory) and
   an instance on it (proxy slug, engine, port, the supervisor's own URL). Use
   **Test connection** before saving.
2. **Models & Recipes** — add a model (a local path, or download one from
   Hugging Face through the supervisor) and create a recipe for it — fields
   depend on the instance's engine (see [Engine differences](#engine-differences)).
3. **Overview** — pick a recipe and swap it in. The swap view shows a live
   diff, step-by-step progress as the supervisor reports it, and the result.

A fresh install shows this same checklist on the Overview page until your
first successful swap.

### Example recipe

A concrete, real-world recipe — a 27B Qwen3 MoE model (INT4), quantized,
running on an Intel GPU host — to show what the less-obvious fields are for.
Your own values will differ; this is here for the escape-hatch fields
(speculative decoding, extra args) that are easy to miss:

| Field | Value |
|---|---|
| Served model name | `qwen3.8-vllm` |
| Max model length | `131072` |
| GPU memory utilization | `0.90` |
| KV cache dtype | `fp8_e4m3` |
| Data type (`--dtype`) | `float16` (left at `auto`, this model silently resolves to `bfloat16` on the Intel stack — set it explicitly) |
| Enforce eager | on |
| Block size | `64` |
| Max num batched tokens | `8192` |
| Enable auto tool choice | on |
| Tool call parser | `qwen3_coder` |
| Reasoning parser | `qwen3` |
| Speculative decoding | on, tokens = `4` |
| Extra args | `enable-mamba-cache-stochastic-rounding` (blank value — boolean flag), `mamba-ssm-cache-dtype` = `float16` |

The **Extra args** row is the general escape hatch for any vLLM flag the
typed recipe fields don't cover — like this model's Mamba-cache options —
without waiting on the dashboard to add a dedicated field for it.

### Example llama.cpp recipe

A llama.cpp recipe has its own, much smaller dial set — no GPU memory
utilization, dtype, or block size, since those are vLLM-specific:

| Field | Value |
|---|---|
| Served model name | `gemma-uncensored` |
| Max model length (`--ctx-size`) | `8192` |
| GPU layers | **All** (or **CPU only**, or a specific count via Extra args) |
| Extra args | any other `llama-server` flag, e.g. `flash-attn` (blank value — boolean flag) |

`--metrics` and a free port are added automatically; you don't set them.

### Example Strata recipe

A real, live-verified config — Qwen4-35B-A3B (UD-Q4_K_XL GGUF) with MTP
speculative decoding, on an Intel Arc Pro B70 (32 GB):

| Field | Value |
|---|---|
| Context (`--context`) | `256k` |
| Drafting (`--drafting`) | `MTP only` |
| MTP fallback (`--mtp`) | left unset — the dashboard's own prep automation fetches and builds the draft-layer runtime the first time a recipe asks for `mtp` drafting, then points this at it automatically |
| Extra args | `kv` = `int8` (Strata's own recommended format for this card/model — `fp16` works but costs twice the KV memory for no speed gain), `access` = `lan` (default is loopback-only) |

This sustained 90-150+ tok/s decode (vs. ~65-73 tok/s with drafting off),
70-80% of MTP's draft tokens accepted, across multi-hour agent sessions well
past 150K tokens of context with no errors or memory growth. See
[Strata hosts](#strata-hosts) for what's still rough around this engine.

### Example Xenithium recipe

A real, live-verified config — the same Qwen4-35B-A3B model as the Strata
example above, but served through Xenithium instead, on the same Intel Arc
Pro B70 (32 GB):

| Field | Value |
|---|---|
| Served name | `qwen4-35b-a3b` |
| Context | `262144` |
| Slots | `16` |
| KV pool tokens | `1048576` |
| KV dtype | `int8-v4` |
| Tensor parallelism | `1` |
| Vision | on |

Remember: every one of these is an *override*. Leaving any of them blank
("engine default") doesn't mean "off" or "zero" — it means "don't touch
this setting, keep whatever the console already has saved for this model."
See [Xenithium hosts](#xenithium-hosts) above if that's not clear yet; it's
the one thing about this engine that doesn't carry over from the others.

### Known recipes

Settings actually loaded and served on one box (**NVIDIA RTX 3060 12 GB,
Intel i7-4790, vLLM 0.33.0**) — a starting point, not a guarantee, for your
own hardware. Unlisted fields are left at defaults (KV cache dtype `auto`,
dtype `auto`, speculative decoding off). The dashboard's **Help** page has a
hardware-neutral guide for working out your own settings.

| Model | Max len | GPU mem | Enforce eager | Batched tokens | Block | Extra |
|---|---|---|---|---|---|---|
| `Qwen/Qwen3-0.6B` | 40960 | 0.90 | on | 8192 | 64 | Small, loads in under a minute; a good first test. |
| `unsloth/gemma-3-4b-it` | 4096 | 0.90 | on | 2048 | 16 | Fits comfortably in 12 GB. |
| `nicklas373/Huihui-gemma-4-12B-it-abliterated-AWQ` (Gemma 4 12B, 4-bit AWQ, **fast**) | 1024 | 0.93 | **off** | 4096 | 16 | Extra arg `max-num-seqs` = `4`; env var `VIS_ENABLED` = `0`. |
| same model, **eager** (neuron map works) | 2048 | 0.95 | on | 4096 | 16 | About 12 tokens/s on that box, far slower than the row above. |

Things that bit during testing:

- **Gemma 4 is multimodal**, so vLLM refuses to start unless *Max batched tokens*
  is at least **2496** (room for one image). The default 2048 fails with
  `max_tokens_per_mm_item (2496) > max_num_batched_tokens`.
- **Gemma 4 GGUF files do not load** in vLLM 0.33 (multimodal GGUF is not
  supported). Use an AWQ or other safetensors build of the same model.
- **Qwen3-0.6B cannot use `mtp` speculative decoding**; leave it off.
- **On a 12 GB card with CUDA graphs on**, graphs and compile buffers come out of
  the GPU memory budget. At 0.85 a 12B 4-bit model leaves almost nothing for the
  KV cache; use 0.93 to 0.95 and cap `max-num-seqs`.

### Eager mode vs CUDA graphs

- **Enforce eager on** runs the model one operation at a time from Python. It
  starts quickly and is the safest setting, but on a slow CPU it can be the
  bottleneck: on the test box vLLM waited on one busy CPU core while the GPU was
  about a third busy.
- **Enforce eager off** lets vLLM compile the model and capture CUDA graphs, which
  replays the whole forward pass at once. It was much faster for generation on the
  same box, at the cost of a longer first start (the swap's *Warm up engine* step
  shows the compile and graph capture) and more GPU memory.
- **The neuron map only works with eager on** (see above).

### Why a model load can take minutes

vLLM reads the whole model from disk, so an uncached first load is limited by
disk speed. From a busy spinning disk (~55 MB/s) a 7.7 GB model took 2.5
minutes; cached, 3 seconds. The swap dialog shows where time goes: *Start new
process* (vLLM importing, ~a minute on a slow CPU), *Load weights*, *Warm up
engine*, *Health check*.
