# M-Helper changelog (handoff notes; newest on top)

## 2026-12-06 (v1.0.5)
- Self-update: footer link "Check for updates" → "Update to vX" → downloads release zip into memory, swaps files
  (*.new → current, old → *.old, rollback on failure), restarts with `--after-update` (waits 20 s for the mutex),
  new instance deletes *.old and refreshes the Program Files startup copy if it ran from elsewhere. Click-only
  (no auto-check). Tested: GitHub check + swap incl. the running exe (scratch v1.0.4 copy), restart handoff with a
  renamed mutex, footer render normal + large text. NOT tested: real elevated Program Files update (needs a v1.0.6).
  v1.0.5 release rebuilt again in place to include it.
- Intel CPU undervolt (experimental, untested on real MSI Intel hardware): Fans + Power slider -125..0 mV
  (default -50), core + cache via OC mailbox MSR 0x150, read-back ±2 mV, rollback on failure, "blocked" hint when
  BIOS Undervolt Protection is on. Saved as `IntelUvEnabled`/`IntelUvMv`, auto-applied with PL/temp. CLI `--uv=`.
  Hardware report shows current offsets. Applies instantly; 60 s guard only watches for a crash afterwards.
  Blocked undervolt (BIOS protection) does not fail PL/temp or untick auto-apply; it unticks itself + amber hint.
- Render check: Intel card forced on this AMD PC via a scratch harness → `release/ui-check_fans_intel_v1.0.5.png`.
- **Released v1.0.5** (workflow zip verified: exe 1.0.5.0 + 3 modules). Replied on #1 (startup guess, undervolt test steps).
- Undervolt slider now defaults to 0 mV (was -50). v1.0.5 release rebuilt in place (old release deleted, tag moved to 934adb1); zip verified.
- Release titles/notes: v1.0.4 + v1.0.5 were bare auto-notes; fixed on GitHub. Workflow now titles "M-Helper <tag>" and
  uses `.github/release-notes/<tag>.md` (write it BEFORE tagging), else auto-notes.
- Next: tomek98543 tests undervolt + Run on Startup on v1.0.5 (asked for exact error text and exe location).

## 2026-12-06 (later)
- tomek98543 (#1) confirmed HWiNFO-restart explanation; asked for Intel OC/undervolt; reported Run on Startup error in
  v1.0.4 ("unable to register the highest-privilege task"). Startup code unchanged since v1.0.0, so likely his setup.
  Guess: v1.0.4 unzipped by hand over `C:\Program Files\M-Helper` → exe owned by the user → elevated-task ACL check refuses.
- Committed locally as v1.0.5 (NOT pushed/released): when running from Program Files\M-Helper, re-secure folder + exe
  before registering; clearer refusal messages. README: Vector 16 HX AI → Community verified, Intel tuning ✅.
- OC/undervolt: pinned IntelMSR.bin 0.2.12 allows writes to 0x150 (OC mailbox = voltage offset/undervolt), 0x1AD/0x650
  (turbo ratios) and 0x620 (uncore). Works only if BIOS has Intel Undervolt Protection off. Not started.
- Next: get tomek's exact error text + where M-Helper.exe runs from; then release v1.0.5. Decide on undervolt feature.
- Synology Drive stalled on the locked, running `M-Helper.exe`. This PC's `blacklist.filter` now has
  `black_name = "M-Helper.exe"` under `[File]` (backup next to it). **Rule:** the exe never syncs; every
  `build.ps1` run also writes `release/M-Helper-build.zip` (exe + modules + docs), and that zip is what other PCs get.
  Other PCs that build or run M-Helper from the synced tree need the same filter line.
- Intel test on Lenovo IdeaPad 5 (i5-1035G1) passed: `release/INTEL-TEST-RESULTS.md` (raw files in `release/intel-test/`).
  PL1/PL2 + temp writes stick and are enforced under load; MMIO read matches HWiNFO "Dynamic"; 40 W shows the cap;
  Intel DTT did not rewrite anything. **Key finding:** HWiNFO reads PL1/PL2 "Static" only at startup, which
  explains "no change in HWiNFO". Fixed from the test: PL2 is raised to PL1 when PL1 > PL2; after Apply (GUI + CLI)
  a hint says to restart HWiNFO; USER_GUIDE has the same hint.
- **Released v1.0.4** (tag v1.0.4, workflow-built zip verified: exe 1.0.4.0 + all 3 modules). Replied on issue #1
  to tomek98543 (HWiNFO restart + ThrottleStop overwriting + power-mode cap + v1.0.4 notes).
- Replied on issue #3 (Crosshair 17 HX AI D2XWGKG, Ultra 9 275HX): Write Safety OK; 0 RPM was real (EC 0x71 duty
  and 0xC8-0xCB RPM all 0; factory curve 0% on low steps); MSI Center still running; TCC limit 80 °C.
- Next: wait for tomek98543's fresh report and #3's feedback; add Crosshair 17 HX AI to the README compatibility
  table once confirmed.

## 2026-12-05
- Intel feedback (Vector 16 HX AI, Ultra 9 275HX): "TDP change not seen in HWiNFO, PROCHOT doesn't work, wants 103 °C".
  Their report showed MSR 0x610 = 240/300 W and TCC = 103 °C, i.e. ThrottleStop's values, not M-Helper's.
- Done (committed locally, NOT pushed, NOT released):
  - Temp limit max 100 → 105 °C (still capped at the CPU's TjMax from MSR 0x1A2).
  - Read-only MMIO PL1/PL2 (MCHBAR 0x59A0) via signed `IntelMCHBAR.bin` (PawnIO.Modules 0.2.12, pinned SHA).
    The CPU obeys the lower of MSR and MMIO; MMIO is set by the power mode (HWiNFO "Dynamic"). PawnIO has
    no MMIO *write*, so M-Helper can't raise it — only show it ("power mode cap") and warn after Apply.
  - Fans + Power warns when something resets the applied limits (ThrottleStop / XTU / firmware).
  - Report: MMIO line, saved settings, other tuning software running (ThrottleStop, XTU, Intel DTT/IPF).
  - `--intel` CLI no longer needs MSI ACPI (works on any Intel laptop). `build.ps1 -Out <path>`.
- Test zip: `release/M-Helper-intel-test.zip` (untested on Intel; this PC is AMD).
- Next: owner tests on the 10th-gen i5 laptop (non-MSI) following `release/INTEL-TEST.md` (results go to
  `release/INTEL-TEST-RESULTS.md`); then bump version, push, release, and reply to the user. Ask that user whether
  ThrottleStop was running and for a fresh report with ThrottleStop closed right after Apply.
