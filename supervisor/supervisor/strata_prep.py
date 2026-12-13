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
import sys
import time
from pathlib import Path
from typing import Callable, Optional

TOOLS_DIR = Path("/opt/strata/terminal/tools")
QWEN4_SPLIT_TOOL = TOOLS_DIR / "qwen4_split_gguf.py"
IQ_PACK_TOOL = TOOLS_DIR / "iq_pack.py"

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

_SHARD_PATTERN = re.compile(r"^(?P<base>.+)-(?P<idx>\d{5})-of-(?P<total>\d{5})\.gguf$", re.IGNORECASE)

# How long between progress heartbeats while a prep subprocess runs (a full trunk-split + pack
# for a 35B model takes several minutes -- the deploy modal needs more than one silent gap).
HEARTBEAT_INTERVAL_SECONDS = 15.0


class PrepFailedError(Exception):
    pass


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
) -> None:
    """Builds whatever needs_prep() found missing: the trunk view beside the shards (Qwen4 only),
    then <data_dir>/packs/<family>-<quant>/ (skipped if its tokenizer is already there -- only the
    trunk went missing, e.g. after a model re-download). Call only when needs_prep() is already
    True -- this itself does not check, so a caller that wants the skip-if-done behaviour must
    ask first (deploy_runner.py does, right before this).

    `record(detail)` is called once at the start of each step and then about every
    `heartbeat_seconds` while it runs, so the deploy modal has something better than a silent
    multi-minute gap to show.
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
                step="splitting_trunk", record=record, heartbeat_seconds=heartbeat_seconds,
            )
        gguf_for_pack = trunk_path

    if not (pack_dir / "tokenizer").is_dir():
        await _run_tool(
            [sys.executable, str(IQ_PACK_TOOL), "--gguf", str(gguf_for_pack), "--out", str(pack_dir), "--compat-bf16"],
            step="packing", record=record, heartbeat_seconds=heartbeat_seconds,
        )


async def _run_tool(
    argv: list[str], step: str, record: Callable[[dict], None], heartbeat_seconds: float,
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
    try:
        while True:
            try:
                await asyncio.wait_for(asyncio.shield(proc.wait()), timeout=heartbeat_seconds)
                break
            except asyncio.TimeoutError:
                record({"step": step, "elapsed_seconds": round(time.monotonic() - start)})
    finally:
        await drain_task

    if proc.returncode != 0:
        raise PrepFailedError(
            f"{Path(argv[1]).name} failed (exit {proc.returncode}): {bytes(tail).decode(errors='replace')[-2000:]}"
        )
