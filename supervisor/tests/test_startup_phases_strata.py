"""StrataStartupTracker against REAL `strata launch` output (captured 2026-12-02, a from-
scratch relaunch on tes.home's Intel Arc Pro B70: raw weights deleted and re-downloaded, no
prepared pack left on disk, see tests/fixtures/strata_qwen_iq3_xxs_fresh_launch.log).

S4.5 (first revision) believed `strata launch` gave no incremental text at all, so the tracker
reported a flat "starting" always. That was wrong -- the fixture shows five real, named stages.
This file replaces that revision's tests with ones against the real log, plus synthetic text
for the one thing the real log never exercised: an intermediate "preparing" percentage (every
quant tried live so far finishes that stage at 100% within seconds -- see the S4 doc's
addendum). That synthetic case is clearly marked as such below; it is not presented as captured.
"""
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent.parent))

from supervisor.startup_phases_strata import StrataStartupSnapshot, StrataStartupTracker

FIXTURE = Path(__file__).parent / "fixtures" / "strata_qwen_iq3_xxs_fresh_launch.log"
LINES = FIXTURE.read_text().splitlines()


def upto(marker: str, inclusive: bool = True) -> str:
    idx = next(i for i, line in enumerate(LINES) if marker in line)
    return "\n".join(LINES[: idx + (1 if inclusive else 0)])


def test_empty_output_is_starting():
    assert StrataStartupTracker().update("").stage == "starting"


def test_checking_engine_begins_at_its_own_line():
    assert StrataStartupTracker().update(upto("Checking the engine", inclusive=False)).stage == "starting"
    assert StrataStartupTracker().update(upto("Checking the engine")).stage == "checking_engine"


def test_preparing_begins_at_its_own_line_with_the_real_captured_percentage():
    snap = StrataStartupTracker().update(upto("Preparing the model files"))
    assert snap.stage == "preparing"
    assert snap.weights_pct == 100  # the only value ever observed live; see module docstring


def test_preparing_reports_whatever_percentage_actually_appears_not_only_100():
    """Synthetic text -- never captured live (every quant tried so far finished in seconds).
    Proves the regex reads the number rather than hardcoding the one value seen so far."""
    text = "Preparing the model files for this graphics card (once, a few minutes)…   45%"
    snap = StrataStartupTracker().update(text)
    assert snap.stage == "preparing"
    assert snap.weights_pct == 45


def test_writing_settings_begins_at_its_own_line():
    assert StrataStartupTracker().update(upto("Preparing the model files")).stage == "preparing"
    assert StrataStartupTracker().update(upto("Writing this launch")).stage == "writing_settings"


def test_loading_model_begins_at_starting_the_engine_line():
    assert StrataStartupTracker().update(upto("Starting the engine and loading the model")).stage == "loading_model"


def test_loading_model_note_tracks_the_latest_elapsed_seconds_tick():
    snap = StrataStartupTracker().update(upto("Loading the model… 7 s"))
    assert snap.stage == "loading_model"
    assert snap.note == "loading, 7s elapsed"

    snap = StrataStartupTracker().update(upto("Loading the model… 14 s"))
    assert snap.note == "loading, 14s elapsed"


def test_ready_begins_only_once_the_model_is_loaded_and_answering():
    snap = StrataStartupTracker().update(upto("Loading the model… 14 s"))
    assert snap.stage == "loading_model"

    snap = StrataStartupTracker().update(upto("The model is loaded and answering"))
    assert snap.stage == "ready"


def test_replaying_the_whole_fixture_visits_every_stage_in_order_and_never_goes_backwards():
    tracker = StrataStartupTracker()
    seen: list[str] = []
    for i in range(1, len(LINES) + 1):
        stage = tracker.update("\n".join(LINES[:i])).stage
        if not seen or seen[-1] != stage:
            seen.append(stage)
    assert seen == ["starting", "checking_engine", "preparing", "writing_settings", "loading_model", "ready"]


def test_stage_does_not_regress_if_the_ring_buffer_drops_old_lines():
    tracker = StrataStartupTracker()
    assert tracker.update(upto("The model is loaded and answering")).stage == "ready"
    assert tracker.update("some unrelated later line").stage == "ready"


def test_weights_pct_is_only_ever_populated_during_preparing():
    for i in range(1, len(LINES) + 1):
        snap = StrataStartupTracker().update("\n".join(LINES[:i]))
        if snap.stage != "preparing":
            assert snap.weights_pct is None


def test_shards_and_graphs_pct_are_always_none():
    """No shard count and no separate graph-capture phase exist in Strata's own output --
    never guessed or synthesized, same spirit as the llama.cpp tracker's own finding."""
    for i in range(1, len(LINES) + 1):
        snap = StrataStartupTracker().update("\n".join(LINES[:i]))
        assert snap.shards is None
        assert snap.graphs_pct is None


def test_note_is_only_ever_populated_during_loading_model():
    for i in range(1, len(LINES) + 1):
        snap = StrataStartupTracker().update("\n".join(LINES[:i]))
        if snap.stage != "loading_model":
            assert snap.note is None


def test_detail_only_contains_the_fields_that_are_known():
    detail = StrataStartupTracker().update(upto("Preparing the model files")).detail()
    assert set(detail) <= {"weights_pct", "shards", "graphs_pct", "note"}
    assert detail["weights_pct"] == 100
    assert StrataStartupTracker().update("").detail() == {}


def test_each_call_gets_a_fresh_tracker_same_contract_as_the_other_engines():
    from supervisor.engines import tracker_for

    assert tracker_for("strata") is not tracker_for("strata")
    assert isinstance(tracker_for("strata"), StrataStartupTracker)


def test_default_snapshot_matches_the_dataclass_default():
    assert StrataStartupTracker().update("nothing recognisable at all") == StrataStartupSnapshot()
