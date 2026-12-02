"""Reads Strata's own launch output and says which phase it is really in (S4.5).

Same job as startup_phases.py's StartupTracker, but for `strata launch`. Captured for real --
a from-scratch relaunch on tes.home (Intel Arc Pro B70), raw weights deleted and re-downloaded,
then launched via --model-path with no prepared pack left on disk, see
tests/fixtures/strata_qwen_iq3_xxs_fresh_launch.log -- not guessed from general knowledge.

Earlier revisions of this file reported a flat "starting" always, on the belief that `strata
launch` (unlike `strata serve --output jsonl`, a separate, unused code path -- see engines.py's
own notes) gives no incremental text to read at all. That belief was wrong: the supervisor
spawns Strata in its default *human* output mode (no --output json), and that mode prints real,
named stages as it goes, each ending in a trailing percentage once that stage finishes. The
earlier version simply never looked.

  starting          spawn -> "Checking the engine for this computer…"
  checking_engine   "Checking the engine..." -> "Preparing the model files..."
                     (percentage trails the completed engine-install check)
  preparing         "Preparing the model files for this graphics card..." -> "Writing this
                     launch's settings…"   (the pack-build step the S4 doc's addendum covers --
                     observed so far only ending at 100% within a few seconds for every "native-
                     ready" quant tried (Qwen IQ3_XXS/IQ2_XS); never yet observed moving through
                     an intermediate percentage, since no slow-path quant has been tried live.
                     The regex below reports whatever percentage actually appears, same as
                     vLLM's shard bar -- it does not assume 100 is the only value possible)
  writing_settings  "Writing this launch's settings…" -> "Starting the engine and loading..."
  loading_model     "Starting the engine and loading the model..." -> "The model is loaded and
                     answering."   (ticks "Loading the model… N s" once a second; N is surfaced
                     as a note, not a percentage -- Strata never gives a total to divide by)
  ready             "The model is loaded and answering." onward

As with the vLLM/llama.cpp trackers, a stage is only reported when its own marker actually
appears; weights_pct is populated only for the "preparing" stage (reusing the existing Detail
field rather than inventing a new one), and nothing here ends the deploy's wait -- that is
still deploy_runner.py's own health poll (S4.6), which also has to tell `/health`'s `loaded`
apart from a merely-running process.
"""
import re
from dataclasses import dataclass
from typing import Optional

CHECKING_ENGINE = re.compile(r"Checking the engine for this computer")
PREPARING = re.compile(r"Preparing the model files for this graphics card[^\n]*?(\d+)%")
WRITING_SETTINGS = re.compile(r"Writing this launch.s settings")
LOADING_START = re.compile(r"Starting the engine and loading the model")
LOADING_TICK = re.compile(r"Loading the model…\s*(\d+)\s*s")
MODEL_READY = re.compile(r"The model is loaded and answering")

STAGES = ("starting", "checking_engine", "preparing", "writing_settings", "loading_model", "ready")


@dataclass(frozen=True)
class StrataStartupSnapshot:
    stage: str = "starting"
    weights_pct: Optional[int] = None  # the "preparing" stage's own trailing percentage; nothing else populates it
    shards: Optional[str] = None  # never populated -- Strata reports no shard count
    graphs_pct: Optional[int] = None  # never populated -- no separate graph-capture phase observed
    note: Optional[str] = None  # elapsed seconds while "loading_model" ticks, e.g. "loading, 7s elapsed"

    def detail(self) -> dict:
        out: dict = {}
        if self.weights_pct is not None:
            out["weights_pct"] = self.weights_pct
        if self.shards is not None:
            out["shards"] = self.shards
        if self.graphs_pct is not None:
            out["graphs_pct"] = self.graphs_pct
        if self.note is not None:
            out["note"] = self.note
        return out


class StrataStartupTracker:
    """Feed it the child's full output text each poll; it returns the current snapshot.

    Same `update(text) -> snapshot` contract as StartupTracker/LlamaCppStartupTracker, and the
    same non-regressing stage rule: the stage never moves backwards, even if the ring buffer
    later drops old lines.
    """

    def __init__(self) -> None:
        self._stage_idx = 0

    def update(self, text: str) -> StrataStartupSnapshot:
        prepare_matches = list(PREPARING.finditer(text))
        tick_matches = list(LOADING_TICK.finditer(text))

        stage_idx = 0
        if CHECKING_ENGINE.search(text):
            stage_idx = 1
        if prepare_matches:
            stage_idx = 2
        if WRITING_SETTINGS.search(text):
            stage_idx = 3
        if LOADING_START.search(text) or tick_matches:
            stage_idx = 4
        if MODEL_READY.search(text):
            stage_idx = 5
        self._stage_idx = max(self._stage_idx, stage_idx)
        stage = STAGES[self._stage_idx]

        weights_pct = None
        if stage == "preparing" and prepare_matches:
            weights_pct = int(prepare_matches[-1].group(1))

        note = None
        if stage == "loading_model" and tick_matches:
            note = f"loading, {tick_matches[-1].group(1)}s elapsed"

        return StrataStartupSnapshot(stage=stage, weights_pct=weights_pct, note=note)
