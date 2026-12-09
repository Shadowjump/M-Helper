M-Helper EC Dump
================

A small read-only tool for MSI laptops that M-Helper cannot control yet.
It collects hardware information so the developer can see whether support can be added.

How to use
1. Close MSI Center, HWiNFO and other hardware monitors.
2. Run M-Helper-EC-Dump.exe. Windows may show "Windows protected your PC":
   click "More info", then "Run anyway". Answer Yes to the administrator prompt.
3. Click OK. If the tool asks to install PawnIO, click Yes. PawnIO is the signed driver it reads
   through (the same one FanControl and LibreHardwareMonitor use); it needs internet for that step.
4. After a few seconds the file M-Helper-EC-dump.txt is saved on your Desktop and opens.
5. Copy all of its text to https://pastebin.com and send the link to the developer.

What it does
- Reads only. It never writes to the embedded controller (EC), the BIOS or any setting.
- Reads: laptop model / BIOS / CPU / GPU names, the ACPI WMI interface list, the EC memory (256 bytes),
  and the ACPI DSDT table (firmware description, the long block of letters at the end of the file).
- The only thing it can install is the PawnIO driver, and only if you click Yes.
- Contains no serial numbers, UUIDs, computer name or user name. The file is not sent anywhere.

Source code: https://github.com/Shadowjump/M-Helper/tree/main/tools/ec-dumper

Third-party: LpcACPIEC.bin (embedded) is from PawnIO.Modules 0.2.12 by namazso,
https://github.com/namazso/PawnIO.Modules, licensed LGPL-2.1-or-later.
