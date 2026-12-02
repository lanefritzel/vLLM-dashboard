"""Strata's own startup phase, honestly reported as "nothing observed" (S4.5).

Same job as startup_phases.py's StartupTracker, but Strata has no lifecycle text to read here.
Confirmed live (2026-12-02, see the S4 doc section 8): the dashboard spawns Strata the same way
the owner's own start-strata.sh/stop-strata.sh scripts do, via plain `strata launch` -- and
`strata launch --output json` prints exactly one line, the final pass/fail result, nothing
during the load. `strata serve --output jsonl` genuinely streams starting/ready/stopping/
draining/stopped records, but that is a different, unused invocation; this phase deliberately
keeps the one-subprocess-per-engine shape (`DeployRunner`/`ProcessManager`, unchanged) rather
than add a second spawn path for one engine.

So there is no stage, percentage or shard count to read from Strata's own output, and inventing
one would be exactly the bug the llama.cpp tracker's own precedent refuses: "a stage is only
reported when its marker actually appears in the output; nothing is faked". This tracker always
reports "starting" with every detail field empty; deploy_runner.py's own health poll (not this
tracker) is what actually ends the wait once /health answers.
"""
from dataclasses import dataclass
from typing import Optional

STAGES = ("starting",)


@dataclass(frozen=True)
class StrataStartupSnapshot:
    stage: str = "starting"
    weights_pct: Optional[int] = None  # never populated -- no lifecycle text to read at all
    shards: Optional[str] = None  # never populated, same reason
    graphs_pct: Optional[int] = None  # never populated, same reason
    note: Optional[str] = None  # never populated, same reason

    def detail(self) -> dict:
        return {}


class StrataStartupTracker:
    """Feed it the child's full output text each poll; it always returns the same snapshot.

    Same `update(text) -> snapshot` contract as StartupTracker/LlamaCppStartupTracker, so
    engines.py can look it up through the one _TRACKERS table without deploy_runner.py knowing
    which tracker it holds.
    """

    def update(self, text: str) -> StrataStartupSnapshot:  # noqa: ARG002 -- contract parity, not read
        return StrataStartupSnapshot()
