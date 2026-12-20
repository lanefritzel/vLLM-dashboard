"""Automatic weight preparation for Strata on Intel Arc (S4.x).

Confirmed live (2026-12-12) by reading Strata's own source inside the published image, not
guessed: `strata_cli/launch/adopt.py`'s `plan()` (the code that decides whether a Qwen4-35B-A3B
GGUF build can start) requires a `trunk40.gguf` (or `trunk40-<QUANT>.gguf` for a build other than
the default `UD-Q4_K_XL` -- `qwen4_family.gguf_trunk_view`) sitting DIRECTLY BESIDE the model's
own downloaded shards, in the --model-path folder itself -- never in the Strata data-dir's packs/
folder. Its own comment: `GGUF_TRUNK_VIEW = "trunk40.gguf"  # written by tools/qwen4_split_gguf.py
beside the shards`. A first attempt at this module got that wrong (wrote the trunk into the pack
directory instead) and failed live on tes.home with exactly the error this would predict:
"trunk40.gguf (the prepared view of the model) is not in /models/Qwen4-35B-A3B/UD-Q4_K_XL".

Separately, `adopt.py` also requires a tokenizer at <data_dir>/packs/<family>-<quant>/tokenizer
(vocab.json/tokenizer.json/tiktoken.model) -- that piece *was* right already: it comes from
running iq_pack.py with --out pointing at that pack directory. The pack it builds there
(native_experts.txt etc.) is passed to the engine as --pack only if the directory exists -- optional,
but the tokenizer is checked unconditionally.

Both tools already ship inside Strata's own published image at /opt/strata/terminal/tools/ --
the exact ones run by hand on tes.home before this module existed. Their only non-stdlib imports
are numpy and regex (confirmed directly from their own source), added for the Strata image alone
via requirements-strata.txt.

Because the trunk now lives beside the raw shards, deleting/re-downloading the model (Models &
Recipes' "delete this model") also deletes the trunk -- that's fine: needs_prep() checks for the
trunk file's presence in the model folder itself (not just the pack's tokenizer), so a missing
trunk after a model re-download is detected and rebuilt automatically on the next swap, from
shard 1 again, the same as a first-ever prep.
"""
from __future__ import annotations

import asyncio
import re
import shutil
import sys
import threading
import time
from pathlib import Path
from typing import Callable, Optional

TOOLS_DIR = Path("/opt/strata/terminal/tools")
QWEN4_SPLIT_TOOL = TOOLS_DIR / "qwen4_split_gguf.py"
IQ_PACK_TOOL = TOOLS_DIR / "iq_pack.py"
MTP_FETCH_TOOL = TOOLS_DIR / "mtp_fetch.py"
MTP_PACK_TOOL = TOOLS_DIR / "mtp_pack.py"
MTP_RT_TOOL = TOOLS_DIR / "mtp_rt.py"

_SHARD_PATTERN = re.compile(r"^(?P<base>.+)-(?P<idx>\d{5})-of-(?P<total>\d{5})\.gguf$", re.IGNORECASE)

# How long between progress heartbeats while a prep subprocess runs (a full trunk-split + pack
# for a 35B model takes several minutes -- the deploy modal needs more than one silent gap).
HEARTBEAT_INTERVAL_SECONDS = 15.0


class PrepFailedError(Exception):
    pass

# The only family confirmed to need the trunk-split precursor -- qwen4_split_gguf.py's own
# docstring ties it specifically to this architecture's merged-tensor GGUF layout. Any other
# family goes straight to iq_pack.py on its own shard 1, same as a non-Qwen4 model always has.
QWEN4_FAMILY = "qwen4-35b-a3b"

# qwen4_family.GGUF_BUILD: the one quant whose trunk view is named "trunk40.gguf" with no quant
# suffix (every other quant's is "trunk40-<QUANT>.gguf", exact case, e.g. "trunk40-UD-IQ4_XS.gguf"
# -- qwen4_family.gguf_trunk_view()'s own string replace keeps the quant's case as-is).
QWEN4_DEFAULT_BUILD = "UD-Q4_K_XL"


def qwen4_trunk_filename(quant: str) -> str:
    """The exact file name adopt.py's plan() looks for beside the shards, for this quant."""
    if quant == QWEN4_DEFAULT_BUILD:
        return "trunk40.gguf"
    return f"trunk40-{quant}.gguf"


# qwen4_family.py's GGUF_PLE_SHARDS, read directly from source: shard 2 (the PLE/n-gram table) is
# byte-identical across every quant of the same PLE type, and Strata's plan() always looks for it
# under the name of whichever quant Unsloth's repo structure names that shared file after -- never
# the quant actually in use. Confirmed live: swapping to UD-IQ4_XS (whose PLE type, like
# UD-Q4_K_XL's and UD-IQ3_XXS's, is "IQ4_NL") failed with "Qwen4-35B-A3B-UD-Q4_K_XL-00002-of-00002
# .gguf (it holds the PLE table) is not in ...", even though the IQ4_XS folder had its OWN
# identically-byte shard 2 under its own quant's name. GGUF_PLE_SHARDS has only two other keys
# ("Q5_1", "Q8_0"), each already named after the one quant that uses it (UD-Q5_K_XL, UD-Q6_K_XL) --
# so only this IQ4_NL group ever needs a second name for the same bytes.
QWEN4_PLE_CANONICAL_SHARD2 = "Qwen4-35B-A3B-UD-Q4_K_XL-00002-of-00002.gguf"
QWEN4_PLE_IQ4_NL_QUANTS = ("UD-Q4_K_XL", "UD-IQ4_XS", "UD-IQ3_XXS")


def shard2_path(model_path: str) -> Optional[Path]:
    """The model folder's own shard 2 (the second half of a 2-shard GGUF set), under whatever
    name it was actually downloaded with -- e.g. Qwen4-35B-A3B-UD-IQ4_XS-00002-of-00002.gguf."""
    p = Path(model_path)
    folder = p.parent if p.is_file() else p
    if not folder.is_dir():
        return None
    for f in folder.glob("*.gguf"):
        m = _SHARD_PATTERN.match(f.name)
        if m and m.group("idx") == "00002":
            return f
    return None


def ensure_qwen4_ple_shard_name(model_path: str, quant: str) -> None:
    """Strata's plan() looks for shard 2 under its PLE type's one shared name (see
    QWEN4_PLE_CANONICAL_SHARD2's own doc comment above), not whatever name this quant's own
    download actually gave it. A no-op once this has run -- idempotent, cheap, and run every time
    (never gated behind needs_prep(): it's unrelated to whether the trunk/pack already exist)."""
    if quant not in QWEN4_PLE_IQ4_NL_QUANTS:
        return
    p = Path(model_path)
    folder = p.parent if p.is_file() else p
    canonical = folder / QWEN4_PLE_CANONICAL_SHARD2
    if canonical.exists():
        return
    actual = shard2_path(model_path)
    if actual is None or actual.name == QWEN4_PLE_CANONICAL_SHARD2:
        return
    canonical.symlink_to(actual.name)


# MTP (speculative decoding): confirmed live from setup.py's own real build of this (grep hit at
# setup.py:11949) -- the BF16 route fetches ONLY the 31 `mtp.*` tensors of Qwen4-35B-A3B's own
# public checkpoint by HTTP range request (mtp_fetch.py's own code uses a real Range header, not
# just its docstring's claim -- checked directly), never the whole ~114 GB repo. One chain,
# shared across every quant (the drafter is the same base model regardless of which GGUF quant is
# serving it), so it lives under <data_dir>/models/qwen4-35b-a3b/mtp-rt/ -- quant-folder-independent,
# survives deleting/re-downloading any one quant's raw weights -- not under the pack dir, and not
# gated on model_path at all.
MTP_HOST = "https://huggingface.co"           # qwen4_family.py's own hf_endpoint() default
MTP_REPO = "Qwen/Qwen4-35B-A3B"                # qwen4_family.MTP_REPO
MTP_REVISION = "849378c8db0d4537b7c6731738147378729d8920"   # qwen4_family.HF_REVISION, pinned
MTP_RT_DIRNAME = "mtp-rt"                      # qwen4_family.GGUF_MTP_RT -- the BF16-route name


def qwen4_models_dir(data_dir: str) -> Path:
    return Path(data_dir) / "models" / QWEN4_FAMILY


def mtp_rt_dir(data_dir: str) -> Path:
    return qwen4_models_dir(data_dir) / MTP_RT_DIRNAME


def wants_mtp(drafting: Optional[str]) -> bool:
    """Whether the recipe's own --drafting value (StrataRecipe.Drafting, already real argv --
    nothing new to wire on the C# side) asks for the draft layer at all.

    Confirmed live (2026-12-13) from runner.py's own resolution for the Qwen4 family:
    `asked_mtp = s.mtp or {"off": "off", "mtp": "on"}.get(str(s.drafting or ""))` -- for this
    family only the literal value "mtp" turns the sidecar on; "auto"/"dflash2"/"dfly" are valid
    --drafting values for OTHER engines/models but fall through as a no-op here (dflash2 is
    explicitly Qwen3.8-Flash-Next-only -- Strata's own launch output says so). Building the
    runtime for any other value would be wasted work Strata will never actually use."""
    return str(drafting or "").strip().lower() == "mtp"


def needs_mtp(data_dir: str) -> bool:
    """False once a previous run already built the runtime -- dense.bin is the last file
    mtp_rt.py writes (named in its own --help text after experts.bin and before dense.txt, its
    own last-listed output)."""
    return not (mtp_rt_dir(data_dir) / "dense.bin").is_file()


async def run_mtp(
    data_dir: str,
    record: Callable[[dict], None],
    heartbeat_seconds: float = HEARTBEAT_INTERVAL_SECONDS,
    cancel_event: Optional[threading.Event] = None,
) -> None:
    """Builds <data_dir>/models/qwen4-35b-a3b/mtp-rt/ from Qwen4-35B-A3B's own public checkpoint.
    Call only when wants_mtp() and needs_mtp() are already True -- this itself does not check,
    same convention as run_prep(). Failure here is NOT meant to fail the whole deploy (the
    drafter is optional -- Strata's own setup.py treats a failed fetch the same way, its exit
    codes OFFLINE/SLOW/NO_ANSWER all just mean "starts without the layer"): the caller should
    catch PrepFailedError and continue, never propagate it into a failed deployment. `cancel_event`
    is forwarded to _run_tool as-is: a cancelled build raises asyncio.CancelledError (not
    PrepFailedError), so the caller's PrepFailedError catch must not swallow a real cancel.
    """
    work_dir = qwen4_models_dir(data_dir) / "mtp-work"
    work_dir.mkdir(parents=True, exist_ok=True)
    try:
        repo_url = f"{MTP_HOST}/{MTP_REPO}/resolve/{MTP_REVISION}/"
        await _run_tool(
            [sys.executable, str(MTP_FETCH_TOOL), "fetch", "--out", str(work_dir), "--repo", repo_url],
            step="fetching_drafter", record=record, heartbeat_seconds=heartbeat_seconds, cancel_event=cancel_event,
        )
        await _run_tool(
            [sys.executable, str(MTP_FETCH_TOOL), "verify", "--out", str(work_dir), "--repo", repo_url],
            step="verifying_drafter", record=record, heartbeat_seconds=heartbeat_seconds, cancel_event=cancel_event,
        )
        packed = work_dir / "mtp-q8_0.gguf"
        await _run_tool(
            [sys.executable, str(MTP_PACK_TOOL), "--src", str(work_dir), "--experts", "q8_0", "--out", str(packed)],
            step="packing_drafter", record=record, heartbeat_seconds=heartbeat_seconds, cancel_event=cancel_event,
        )
        await _run_tool(
            [sys.executable, str(MTP_RT_TOOL), "--gguf", str(packed), "--out", str(mtp_rt_dir(data_dir))],
            step="building_drafter_runtime", record=record, heartbeat_seconds=heartbeat_seconds, cancel_event=cancel_event,
        )
    finally:
        shutil.rmtree(work_dir, ignore_errors=True)


def pack_dir_name(family: str, quant: str) -> str:
    """<family>-<quant, lowercased> -- the exact pack folder name Strata itself expects under
    <data-dir>/packs/, confirmed against a real Strata error message that named this folder
    directly (it was looking for a pack that didn't exist yet)."""
    return f"{family}-{quant.lower()}"


def shard1_path(model_path: str) -> Optional[Path]:
    """The model's shard-1 GGUF file. `model_path` is already shard 1 for a model the download
    picker added (AddModelDialog's convention), but this also tolerates a folder (a model added
    by hand with a directory path) -- Strata's own --model-path accepts either."""
    p = Path(model_path)
    if p.is_file():
        return p
    if not p.is_dir():
        return None
    ggufs = [f for f in p.glob("*.gguf") if not f.name.lower().startswith("trunk")]
    for f in ggufs:
        m = _SHARD_PATTERN.match(f.name)
        if m and m.group("idx") == "00001":
            return f
    return ggufs[0] if ggufs else None


def needs_prep(model_path: str, data_dir: str, family: str, quant: str) -> bool:
    """False once a previous prep already finished everything adopt.py's plan() checks for:
    the trunk view beside the shards (Qwen4 only -- every other family reads its shard directly,
    nothing to split) AND the pack's tokenizer/ (the last thing iq_pack.py writes, per its own
    docstring: "written last, so a pack without it is not finished"). True again, for Qwen4, if
    the model folder was deleted and re-downloaded since: the trunk went with it even though the
    pack/tokenizer under data_dir did not."""
    if family == QWEN4_FAMILY:
        trunk_path = Path(model_path) / qwen4_trunk_filename(quant)
        if not trunk_path.is_file():
            return True
    pack_dir = Path(data_dir) / "packs" / pack_dir_name(family, quant)
    return not (pack_dir / "tokenizer").is_dir()


async def run_prep(
    model_path: str,
    family: str,
    quant: str,
    data_dir: str,
    record: Callable[[dict], None],
    heartbeat_seconds: float = HEARTBEAT_INTERVAL_SECONDS,
    cancel_event: Optional[threading.Event] = None,
) -> None:
    """Builds whatever needs_prep() found missing: the trunk view beside the shards (Qwen4 only),
    then <data_dir>/packs/<family>-<quant>/ (skipped if its tokenizer is already there -- only the
    trunk went missing, e.g. after a model re-download). Call only when needs_prep() is already
    True -- this itself does not check, so a caller that wants the skip-if-done behaviour must
    ask first (deploy_runner.py does, right before this).

    `record(detail)` is called once at the start of each step and then about every
    `heartbeat_seconds` while it runs, so the deploy modal has something better than a silent
    multi-minute gap to show. `cancel_event` is forwarded to _run_tool as-is: a cancelled build
    raises asyncio.CancelledError (not PrepFailedError), so the caller's PrepFailedError catch
    must not swallow a real cancel.
    """
    model_dir = Path(model_path)
    if model_dir.is_file():
        model_dir = model_dir.parent
    shard1 = shard1_path(model_path)
    if shard1 is None:
        raise PrepFailedError(f"no .gguf file found under {model_path!r} to prepare")

    pack_dir = Path(data_dir) / "packs" / pack_dir_name(family, quant)
    pack_dir.mkdir(parents=True, exist_ok=True)

    gguf_for_pack = shard1
    if family == QWEN4_FAMILY:
        # Beside the shards, inside the model's own folder -- confirmed from Strata's own
        # adopt.py/qwen4_family.py source, see this module's docstring. Not the pack directory.
        trunk_path = model_dir / qwen4_trunk_filename(quant)
        if not trunk_path.is_file():
            await _run_tool(
                [sys.executable, str(QWEN4_SPLIT_TOOL), "--gguf", str(shard1), "--out", str(trunk_path)],
                step="splitting_trunk", record=record, heartbeat_seconds=heartbeat_seconds, cancel_event=cancel_event,
            )
        gguf_for_pack = trunk_path

    if not (pack_dir / "tokenizer").is_dir():
        await _run_tool(
            [sys.executable, str(IQ_PACK_TOOL), "--gguf", str(gguf_for_pack), "--out", str(pack_dir), "--compat-bf16"],
            step="packing", record=record, heartbeat_seconds=heartbeat_seconds, cancel_event=cancel_event,
        )


async def _run_tool(
    argv: list[str], step: str, record: Callable[[dict], None], heartbeat_seconds: float,
    cancel_event: Optional[threading.Event] = None,
) -> None:
    proc = await asyncio.create_subprocess_exec(
        *argv, stdout=asyncio.subprocess.PIPE, stderr=asyncio.subprocess.STDOUT,
    )
    tail = bytearray()

    async def _drain() -> None:
        # Keeps the pipe read continuously (a filled stdout pipe would otherwise deadlock a
        # tool that logs more than the OS pipe buffer), bounded the same way ProcessManager's
        # own ring buffer is -- only the last ~20KB is kept, for a failure message.
        assert proc.stdout is not None
        async for line in proc.stdout:
            tail.extend(line)
            del tail[: max(0, len(tail) - 20_000)]

    drain_task = asyncio.create_task(_drain())
    start = time.monotonic()
    record({"step": step, "elapsed_seconds": 0})
    cancelled = False
    try:
        while True:
            # Checked up front too (not just via the except clause below), so a cancel that
            # lands between heartbeats doesn't even have to wait for asyncio to deliver it --
            # same reasoning as _watch_startup's own cancel_event check.
            if cancel_event is not None and cancel_event.is_set():
                cancelled = True
                break
            try:
                await asyncio.wait_for(asyncio.shield(proc.wait()), timeout=heartbeat_seconds)
                break
            except asyncio.TimeoutError:
                record({"step": step, "elapsed_seconds": round(time.monotonic() - start)})
    except asyncio.CancelledError:
        # The common case: a real task cancellation (DeployRunner.cancel_deploy calls both
        # cancel_event.set() and task.cancel() together) almost always lands while suspended
        # inside the wait_for() above, not at the cancel_event check at the top of the loop --
        # asyncio.shield() there exists so the heartbeat's own timeout can't kill proc.wait(),
        # but that also means it shields proc.wait() from a REAL cancellation of this coroutine
        # the exact same way: without catching it here, CancelledError would propagate straight
        # to the `finally` below and leave the tool subprocess running, un-killed and
        # un-awaited, for however long it takes to finish on its own. So cancellation is caught
        # here explicitly, not just polled for above.
        cancelled = True
    finally:
        if cancelled and proc.returncode is None:
            proc.kill()
            await proc.wait()
        await drain_task

    if cancelled:
        raise asyncio.CancelledError()

    if proc.returncode != 0:
        raise PrepFailedError(
            f"{Path(argv[1]).name} failed (exit {proc.returncode}): {bytes(tail).decode(errors='replace')[-2000:]}"
        )
