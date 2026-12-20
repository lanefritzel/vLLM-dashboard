# Pick up here after the restart (2026-12-13)

Not committed, not for the repo — just a scratch note to resume the conversation.
Safe to delete once we're back on track.

## Where we are

Branch `feature/strata-qwen4`, 3 commits ahead of where the day started:
`a512aff` (weight prep automation), `c5897c7` (MTP speculative decoding
automation), `ae6f7ae` (README Strata docs + Advanced-section disclosure
arrow fix — committed this session).

Extensive real-hardware validation done tonight on tes.home (Qwen4-35B-A3B,
UD-Q4_K_XL, Intel Arc Pro B70, 256K context, `--kv int8`, MTP drafting):
multiple long opencode and pi agent sessions, including one that ran until
pi's own context compaction kicked in — all clean, no errors, no RAM/VRAM
leaks, tok/s and draft-acceptance numbers all healthy throughout. MTP's
verify false-failure bug and the `--drafting auto` no-op bug (both found
and fixed earlier this branch) are confirmed solid under real load.

## Agreed plan: merge `feature/strata-qwen4` into `main` once reviewed

User wants to push this to Docker Hub + GitHub "the way everyone else would."
Decision made: llama.cpp Qwen4 support (originally "Phase D") is explicitly
**out of scope for this merge** — user doesn't have the hardware to test it;
it'll be a separate, later piece of work. Strata ships now, clearly marked
experimental in the README (already done).

Ran `/code-review medium` against `main` before merging. One reported
finding was a false positive (verified and explained to the user: `--family`
*is* reaching the supervisor via the recipe's `ExtraArgs`, which are appended
to argv last — `StrataArgBuilder.cs:100-101` — so prep automation does run;
the review bot didn't know that's how the user's real recipe is configured).
Two findings are real and confirmed by reading the code directly:

0. **FIXED (this session):** `SwapCeremonyDialog.razor`'s `Steps` now drops
   `preparing_weights`/`preparing_drafter` for every engine except Strata.
   `SwapCeremonyDialogTests.cs` step-count/index assertions updated to match
   (vLLM: 7 steps, llama.cpp: 6 steps). Full `Dashboard.Web.Tests` suite
   passes (141/141). Not yet re-run against `main` merge or pushed.

1. **FIXED (this session): cancel doesn't work during Strata weight-prep or
   MTP build.** `cancel_event` is now threaded from `_run_deploy` through
   `_ensure_strata_pack`/`_ensure_strata_mtp` into `strata_prep.run_prep`/
   `run_mtp`/`_run_tool`. Turned out polling `cancel_event.is_set()` alone
   (the originally-planned fix, same shape as `_watch_startup`) was not
   enough: `_run_tool`'s heartbeat loop awaits
   `asyncio.wait_for(asyncio.shield(proc.wait()), timeout=...)`, and that
   `asyncio.shield()` also shields the tool subprocess from a REAL asyncio
   task cancellation landing mid-`wait_for` (confirmed by reproducing the
   old code in isolation: cancelling left the subprocess running orphaned,
   `os.kill(pid, 0)` still succeeding). `_run_tool` now also catches
   `asyncio.CancelledError` directly and kills the subprocess before
   re-raising. New test: `test_run_tool_cancel_kills_the_subprocess_instead_of_leaving_it_running`
   in `supervisor/tests/test_strata_prep.py`. Full supervisor suite passes
   (281/281).

2. **Every vLLM/llama.cpp swap now shows two irrelevant Strata-only steps.**
   `src/Dashboard.Web/Components/Overview/SwapCeremonyDialog.razor`'s
   `AllSteps` (line ~181) unconditionally includes `"preparing_weights"` /
   `"preparing_drafter"` ("Prepare weights for this card" / "Prepare
   speculative decoding"). The `Steps` property (line ~198) only filters out
   `warming_up` for llama.cpp — nothing filters these two out for non-Strata
   engines. Confirmed by the PR's own test file: llamacpp step-count
   assertions moved from 6 to 8. Fix: filter both steps out unless
   `Instance.EngineType == Strata` (same shape as the existing
   `EngineCapabilities.Has(..., WarmupPhase)` filter just above it).

Two minor nits, NOT blocking:
- `StrataArgBuilder.cs` line ~48: `.gguf`-at-container-root path stripping
  uses `lastSlash > 0`, so a root-level file (`/model.gguf`) wouldn't get
  stripped correctly (edge case, unlikely path shape).
- `supervisor/supervisor/downloads.py` `_dir_size()` (line ~148) walks the
  whole destination dir every 1s poll during a download — fine today, could
  add I/O load on a very large multi-file download.

## Next action

Both findings (#1 and #2) are now fixed and their test suites pass
(supervisor 281/281, Dashboard.Web.Tests 141/141), but nothing has been
committed yet — still just working-tree edits, waiting for an explicit
"commit" from the user. After that: merge `feature/strata-qwen4` into
`main` and push to GitHub + Docker Hub (also needs explicit go-ahead).
Phase D (llama.cpp Qwen4) stays a separate future branch.

## Standing rules to keep honoring (already in CLAUDE.md / memory)

- No Claude/AI attribution anywhere in this repo (commits, PRs, comments) —
  hard rule, violated 4 times already historically.
- Never commit without an explicit "commit" from the user, scoped to
  just-finished work.
- Always ask before touching anything on tes.home or another live/remote
  system.
- Read full functions + trace callers/callees before editing, every time.
- Never push to GitHub or Docker Hub without explicit go-ahead — this is a
  "visible to others" action per the global rules on risky actions.
