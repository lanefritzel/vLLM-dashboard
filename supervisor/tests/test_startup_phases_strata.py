"""S4.5: Strata has no lifecycle text to read from its own output (confirmed live,
2026-12-02 -- see the S4 doc section 8), so its tracker reports "starting" and nothing
else, no matter what it's fed -- never an invented percentage or phase name."""
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent.parent))

from supervisor.startup_phases_strata import StrataStartupSnapshot, StrataStartupTracker


def test_tracker_always_reports_starting():
    tracker = StrataStartupTracker()
    assert tracker.update("").stage == "starting"
    assert tracker.update("anything at all, even real Strata log text").stage == "starting"


def test_tracker_never_populates_any_detail_field():
    tracker = StrataStartupTracker()
    snap = tracker.update("loading model... 50% done\nlistening on http://...")
    assert snap == StrataStartupSnapshot()
    assert snap.detail() == {}


def test_each_call_gets_a_fresh_tracker_same_contract_as_the_other_engines():
    from supervisor.engines import tracker_for

    assert tracker_for("strata") is not tracker_for("strata")
    assert isinstance(tracker_for("strata"), StrataStartupTracker)
