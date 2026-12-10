M-Helper 1.0.15.2 - test build: why is my Intel undervolt not accepted?
======================================================================

What is new: when an undervolt fails, M-Helper now shows which step failed and
the error it got, instead of just blaming the BIOS. The Hardware Report has the
details. How the undervolt itself is applied has NOT changed, so this build is
meant to find the cause, not to fix it yet.

Honest note: this build has not run on an Intel laptop yet.

Before you start
----------------
1. Exit any M-Helper that is running (tray icon -> Exit).
2. Unzip this folder anywhere and run M-Helper.exe.
3. Please don't let M-Helper update itself until you have sent your reports.

Test 1: M-Helper alone
----------------------
1. Restart the laptop. Don't open ThrottleStop or Ghost Deck. If an older
   M-Helper starts with Windows, exit it, then run this one.
2. Open Fans + Power. Tick only "CPU Undervolt", leave "Cache same as core"
   ticked, set -30 mV and click "Apply Intel Tuning".
3. Right away, without closing M-Helper: right-click its tray icon ->
   "Save Hardware Report...". The details are lost when M-Helper closes.
4. Only if it failed: untick "Cache same as core", set core -30 and cache 0,
   tick "CPU Undervolt" again, Apply, and save a second report.

Test 2: ThrottleStop
--------------------
1. Restart. Apply your usual undervolt in ThrottleStop, then exit it completely.
2. Run this M-Helper, apply nothing, and save a Hardware Report.

Paste the reports on https://pastebin.com and send the links, plus the undervolt
values you use in ThrottleStop.

If the laptop freezes or crashes, restart it: that resets the undervolt.
