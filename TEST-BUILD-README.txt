M-Helper 1.0.40.1 - test build for GitHub issue #22 (Katana 15 HX B14WFK, GPU MUX switch), not a normal release.

v1.0.40 plus:
- GPU MUX switch: also accepts the 21-byte firmware variable (MsiDCVarData) this laptop has. The first 20 bytes
  match the laptops where M-Helper already knows the layout; the extra byte is written back exactly as it was read.
  All other checks stay: read-back after the write, EC acknowledgement, and putting the old value back if either fails.
- Greyed-out checkboxes are readable on the dark windows.

The 21-byte write has NOT been run on any laptop yet.

How to test:
1. Exit M-Helper (tray icon -> Exit). Replace M-Helper.exe with the one in this zip (keep a copy of the old one).
2. Before switching, check that the GPU card shows the mode you are really in (your report said Discrete). If it doesn't, stop and say so.
3. Save your work, pick the other mode (MSHybrid or Discrete) and click YES. The laptop shuts down completely.
   Turn it on again with the power button. (With Windows Fast Startup on, a normal shut down may not apply the switch.)
4. Check the mode in M-Helper and in Task Manager, save a hardware report, then switch back the same way.
5. Attach the report. If there is an error message, send its exact text and don't try again.
