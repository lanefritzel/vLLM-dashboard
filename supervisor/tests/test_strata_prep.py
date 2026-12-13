"""Strata-on-Intel-Arc automatic weight prep (S4.x) -- see strata_prep.py's own doc comment
for why this exists at all. Uses fake stand-in scripts for qwen4_split_gguf.py/iq_pack.py
(monkeypatched tool paths) rather than the real ones, which only ship inside Strata's own image.
"""
from __future__ import annotations

import asyncio
import sys
import textwrap
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent.parent))

from supervisor import strata_prep


def run(coro):
    return asyncio.run(coro)


def test_ensure_qwen4_ple_shard_name_symlinks_the_canonical_name(tmp_path: Path) -> None:
    model_dir = tmp_path / "model"
    model_dir.mkdir()
    shard2 = model_dir / "Qwen4-35B-A3B-UD-IQ4_XS-00002-of-00002.gguf"
    shard2.write_bytes(b"ple-table")

    strata_prep.ensure_qwen4_ple_shard_name(str(model_dir), "UD-IQ4_XS")

    canonical = model_dir / strata_prep.QWEN4_PLE_CANONICAL_SHARD2
    assert canonical.is_symlink()
    assert canonical.read_bytes() == b"ple-table"


def test_ensure_qwen4_ple_shard_name_is_a_noop_for_the_default_build(tmp_path: Path) -> None:
    model_dir = tmp_path / "model"
    model_dir.mkdir()
    shard2 = model_dir / "Qwen4-35B-A3B-UD-Q4_K_XL-00002-of-00002.gguf"
    shard2.write_bytes(b"ple-table")

    strata_prep.ensure_qwen4_ple_shard_name(str(model_dir), "UD-Q4_K_XL")

    # The actual shard 2 IS already the canonical name here -- nothing extra should appear.
    assert sorted(p.name for p in model_dir.iterdir()) == [strata_prep.QWEN4_PLE_CANONICAL_SHARD2]


def test_ensure_qwen4_ple_shard_name_is_a_noop_once_the_symlink_exists(tmp_path: Path) -> None:
    model_dir = tmp_path / "model"
    model_dir.mkdir()
    shard2 = model_dir / "Qwen4-35B-A3B-UD-IQ4_XS-00002-of-00002.gguf"
    shard2.write_bytes(b"ple-table")
    canonical = model_dir / strata_prep.QWEN4_PLE_CANONICAL_SHARD2
    canonical.symlink_to(shard2.name)

    strata_prep.ensure_qwen4_ple_shard_name(str(model_dir), "UD-IQ4_XS")  # must not raise (FileExistsError)

    assert canonical.read_bytes() == b"ple-table"


def test_ensure_qwen4_ple_shard_name_ignores_quants_outside_the_iq4_nl_group(tmp_path: Path) -> None:
    model_dir = tmp_path / "model"
    model_dir.mkdir()
    (model_dir / "Qwen4-35B-A3B-UD-Q5_K_XL-00002-of-00002.gguf").write_bytes(b"q5-table")

    strata_prep.ensure_qwen4_ple_shard_name(str(model_dir), "UD-Q5_K_XL")

    assert not (model_dir / strata_prep.QWEN4_PLE_CANONICAL_SHARD2).exists()


def test_pack_dir_name_lowercases_the_quant() -> None:
    assert strata_prep.pack_dir_name("qwen4-35b-a3b", "UD-Q4_K_XL") == "qwen4-35b-a3b-ud-q4_k_xl"


def test_shard1_path_from_a_folder_picks_shard_00001(tmp_path: Path) -> None:
    model_dir = tmp_path / "UD-Q4_K_XL"
    model_dir.mkdir()
    shard2 = model_dir / "Model-UD-Q4_K_XL-00002-of-00002.gguf"
    shard1 = model_dir / "Model-UD-Q4_K_XL-00001-of-00002.gguf"
    shard2.write_bytes(b"2")
    shard1.write_bytes(b"1")

    assert strata_prep.shard1_path(str(model_dir)) == shard1


def test_shard1_path_ignores_an_existing_trunk_file(tmp_path: Path) -> None:
    model_dir = tmp_path / "UD-IQ4_XS"
    model_dir.mkdir()
    (model_dir / "trunk40-UD-IQ4_XS.gguf").write_bytes(b"t")
    only_real = model_dir / "Model-UD-IQ4_XS-00001-of-00001.gguf"
    only_real.write_bytes(b"1")

    assert strata_prep.shard1_path(str(model_dir)) == only_real


def test_shard1_path_accepts_a_direct_file(tmp_path: Path) -> None:
    f = tmp_path / "model.gguf"
    f.write_bytes(b"1")
    assert strata_prep.shard1_path(str(f)) == f


def test_shard1_path_is_none_for_an_empty_folder(tmp_path: Path) -> None:
    assert strata_prep.shard1_path(str(tmp_path)) is None


def test_needs_prep_is_true_until_tokenizer_exists(tmp_path: Path) -> None:
    model_dir = tmp_path / "model"
    model_dir.mkdir()
    data_dir = tmp_path / "data"
    assert strata_prep.needs_prep(str(model_dir), str(data_dir), "some-other-family", "IQ3_XXS") is True

    pack_dir = data_dir / "packs" / "some-other-family-iq3_xxs"
    (pack_dir / "tokenizer").mkdir(parents=True)
    assert strata_prep.needs_prep(str(model_dir), str(data_dir), "some-other-family", "IQ3_XXS") is False


def test_needs_prep_is_true_for_qwen4_until_the_trunk_is_beside_the_shards(tmp_path: Path) -> None:
    model_dir = tmp_path / "model"
    model_dir.mkdir()
    data_dir = tmp_path / "data"
    pack_dir = data_dir / "packs" / "qwen4-35b-a3b-ud-q4_k_xl"
    (pack_dir / "tokenizer").mkdir(parents=True)

    # Tokenizer's already there, but the trunk is missing from the model folder -- still needs prep.
    assert strata_prep.needs_prep(str(model_dir), str(data_dir), "qwen4-35b-a3b", "UD-Q4_K_XL") is True

    (model_dir / "trunk40.gguf").write_bytes(b"trunk")
    assert strata_prep.needs_prep(str(model_dir), str(data_dir), "qwen4-35b-a3b", "UD-Q4_K_XL") is False


def test_needs_prep_uses_the_quant_suffixed_trunk_name_for_a_non_default_build(tmp_path: Path) -> None:
    model_dir = tmp_path / "model"
    model_dir.mkdir()
    data_dir = tmp_path / "data"
    (data_dir / "packs" / "qwen4-35b-a3b-ud-iq4_xs" / "tokenizer").mkdir(parents=True)

    assert strata_prep.needs_prep(str(model_dir), str(data_dir), "qwen4-35b-a3b", "UD-IQ4_XS") is True
    (model_dir / "trunk40-UD-IQ4_XS.gguf").write_bytes(b"trunk")
    assert strata_prep.needs_prep(str(model_dir), str(data_dir), "qwen4-35b-a3b", "UD-IQ4_XS") is False


def _fake_tool(tmp_path: Path, name: str, body: str) -> Path:
    path = tmp_path / name
    path.write_text(textwrap.dedent(body))
    return path


def test_run_prep_qwen4_runs_split_then_pack_and_reports_both_steps(tmp_path: Path, monkeypatch) -> None:
    model_dir = tmp_path / "model"
    model_dir.mkdir()
    shard1 = model_dir / "Model-UD-Q4_K_XL-00001-of-00002.gguf"
    shard1.write_bytes(b"1")
    (model_dir / "Model-UD-Q4_K_XL-00002-of-00002.gguf").write_bytes(b"2")

    data_dir = tmp_path / "data"

    split_tool = _fake_tool(tmp_path, "fake_split.py", """\
        import argparse, pathlib
        p = argparse.ArgumentParser()
        p.add_argument("--gguf"); p.add_argument("--out")
        a = p.parse_args()
        pathlib.Path(a.out).write_bytes(b"trunk")
        """)
    pack_tool = _fake_tool(tmp_path, "fake_pack.py", """\
        import argparse, pathlib
        p = argparse.ArgumentParser()
        p.add_argument("--gguf"); p.add_argument("--out"); p.add_argument("--compat-bf16", action="store_true")
        a = p.parse_args()
        out = pathlib.Path(a.out)
        (out / "tokenizer").mkdir(parents=True, exist_ok=True)
        (out / "index.txt").write_text("ok")
        """)
    monkeypatch.setattr(strata_prep, "QWEN4_SPLIT_TOOL", split_tool)
    monkeypatch.setattr(strata_prep, "IQ_PACK_TOOL", pack_tool)

    steps: list[dict] = []
    run(strata_prep.run_prep(
        str(shard1), "qwen4-35b-a3b", "UD-Q4_K_XL", str(data_dir), record=steps.append, heartbeat_seconds=0.05,
    ))

    pack_dir = data_dir / "packs" / "qwen4-35b-a3b-ud-q4_k_xl"
    assert (pack_dir / "tokenizer").is_dir()
    assert (pack_dir / "index.txt").read_text() == "ok"
    # The trunk file was written BESIDE the shards, in the model's own folder -- confirmed from
    # Strata's own adopt.py/qwen4_family.py source (see strata_prep.py's doc comment), never in
    # the pack dir.
    assert (model_dir / "trunk40.gguf").read_bytes() == b"trunk"
    assert steps[0]["step"] == "splitting_trunk"
    assert "packing" in [s["step"] for s in steps]


def test_run_prep_qwen4_skips_the_split_step_when_the_trunk_is_already_there(tmp_path: Path, monkeypatch) -> None:
    model_dir = tmp_path / "model"
    model_dir.mkdir()
    shard1 = model_dir / "Model-UD-Q4_K_XL-00001-of-00002.gguf"
    shard1.write_bytes(b"1")
    (model_dir / "Model-UD-Q4_K_XL-00002-of-00002.gguf").write_bytes(b"2")
    (model_dir / "trunk40.gguf").write_bytes(b"already-built")
    data_dir = tmp_path / "data"

    split_tool = _fake_tool(tmp_path, "fake_split_must_not_run.py", """\
        import sys
        sys.exit(1)
        """)
    pack_tool = _fake_tool(tmp_path, "fake_pack.py", """\
        import argparse, pathlib
        p = argparse.ArgumentParser()
        p.add_argument("--gguf"); p.add_argument("--out"); p.add_argument("--compat-bf16", action="store_true")
        a = p.parse_args()
        assert a.gguf.endswith("trunk40.gguf"), "must pack the existing trunk, not re-derive it"
        pathlib.Path(a.out, "tokenizer").mkdir(parents=True, exist_ok=True)
        """)
    monkeypatch.setattr(strata_prep, "QWEN4_SPLIT_TOOL", split_tool)
    monkeypatch.setattr(strata_prep, "IQ_PACK_TOOL", pack_tool)

    run(strata_prep.run_prep(
        str(shard1), "qwen4-35b-a3b", "UD-Q4_K_XL", str(data_dir), record=lambda d: None, heartbeat_seconds=0.05,
    ))

    assert (model_dir / "trunk40.gguf").read_bytes() == b"already-built"


def test_run_prep_qwen4_skips_packing_when_only_the_trunk_was_missing(tmp_path: Path, monkeypatch) -> None:
    model_dir = tmp_path / "model"
    model_dir.mkdir()
    shard1 = model_dir / "Model-UD-Q4_K_XL-00001-of-00002.gguf"
    shard1.write_bytes(b"1")
    (model_dir / "Model-UD-Q4_K_XL-00002-of-00002.gguf").write_bytes(b"2")
    data_dir = tmp_path / "data"
    pack_dir = data_dir / "packs" / "qwen4-35b-a3b-ud-q4_k_xl"
    (pack_dir / "tokenizer").mkdir(parents=True)  # a pack already exists -- only the trunk went missing

    split_tool = _fake_tool(tmp_path, "fake_split.py", """\
        import argparse, pathlib
        p = argparse.ArgumentParser()
        p.add_argument("--gguf"); p.add_argument("--out")
        a = p.parse_args()
        pathlib.Path(a.out).write_bytes(b"trunk")
        """)
    pack_tool = _fake_tool(tmp_path, "fake_pack_must_not_run.py", """\
        import sys
        sys.exit(1)
        """)
    monkeypatch.setattr(strata_prep, "QWEN4_SPLIT_TOOL", split_tool)
    monkeypatch.setattr(strata_prep, "IQ_PACK_TOOL", pack_tool)

    run(strata_prep.run_prep(
        str(shard1), "qwen4-35b-a3b", "UD-Q4_K_XL", str(data_dir), record=lambda d: None, heartbeat_seconds=0.05,
    ))

    assert (model_dir / "trunk40.gguf").read_bytes() == b"trunk"


def test_run_prep_non_qwen4_skips_the_split_step(tmp_path: Path, monkeypatch) -> None:
    model_dir = tmp_path / "model"
    model_dir.mkdir()
    shard1 = model_dir / "Model-IQ3_XXS-00001-of-00001.gguf"
    shard1.write_bytes(b"1")
    data_dir = tmp_path / "data"

    pack_tool = _fake_tool(tmp_path, "fake_pack.py", """\
        import argparse, pathlib
        p = argparse.ArgumentParser()
        p.add_argument("--gguf"); p.add_argument("--out"); p.add_argument("--compat-bf16", action="store_true")
        a = p.parse_args()
        assert "trunk" not in a.gguf, "non-Qwen4 must pack shard 1 directly, never a trunk file"
        out = pathlib.Path(a.out)
        (out / "tokenizer").mkdir(parents=True, exist_ok=True)
        """)
    monkeypatch.setattr(strata_prep, "IQ_PACK_TOOL", pack_tool)

    run(strata_prep.run_prep(
        str(shard1), "some-other-family", "IQ3_XXS", str(data_dir), record=lambda d: None, heartbeat_seconds=0.05,
    ))

    pack_dir = data_dir / "packs" / "some-other-family-iq3_xxs"
    assert (pack_dir / "tokenizer").is_dir()


def test_run_prep_raises_with_the_tool_s_own_output_on_failure(tmp_path: Path, monkeypatch) -> None:
    model_dir = tmp_path / "model"
    model_dir.mkdir()
    shard1 = model_dir / "Model-IQ3_XXS-00001-of-00001.gguf"
    shard1.write_bytes(b"1")
    data_dir = tmp_path / "data"

    pack_tool = _fake_tool(tmp_path, "fake_pack_fails.py", """\
        import sys
        print("a real failure message from the tool")
        sys.exit(3)
        """)
    monkeypatch.setattr(strata_prep, "IQ_PACK_TOOL", pack_tool)

    try:
        run(strata_prep.run_prep(
            str(shard1), "some-other-family", "IQ3_XXS", str(data_dir), record=lambda d: None, heartbeat_seconds=0.05,
        ))
        assert False, "expected PrepFailedError"
    except strata_prep.PrepFailedError as exc:
        assert "a real failure message from the tool" in str(exc)


def test_run_prep_emits_heartbeats_for_a_slow_tool(tmp_path: Path, monkeypatch) -> None:
    model_dir = tmp_path / "model"
    model_dir.mkdir()
    shard1 = model_dir / "Model-IQ3_XXS-00001-of-00001.gguf"
    shard1.write_bytes(b"1")
    data_dir = tmp_path / "data"

    pack_tool = _fake_tool(tmp_path, "fake_pack_slow.py", """\
        import argparse, pathlib, time
        p = argparse.ArgumentParser()
        p.add_argument("--gguf"); p.add_argument("--out"); p.add_argument("--compat-bf16", action="store_true")
        a = p.parse_args()
        time.sleep(0.2)
        out = pathlib.Path(a.out)
        (out / "tokenizer").mkdir(parents=True, exist_ok=True)
        """)
    monkeypatch.setattr(strata_prep, "IQ_PACK_TOOL", pack_tool)

    steps: list[dict] = []
    run(strata_prep.run_prep(
        str(shard1), "some-other-family", "IQ3_XXS", str(data_dir), record=steps.append, heartbeat_seconds=0.05,
    ))

    elapsed_values = [s["elapsed_seconds"] for s in steps if s["step"] == "packing"]
    assert len(elapsed_values) >= 2  # the initial 0 plus at least one real heartbeat
