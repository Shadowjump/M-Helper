# SteelSeries KLC (1038:1122): what SteelSeries GG sends

Decoded 2026-12-17 from one capture on a Stealth A16 AI+ A3XWIG (BIOS E15FLAMS.10B; GG; steps 01-06 + 08).
Decoder: `decode_capture.py`. Background: github.com/Askannz/msi-perkeyrgb (`msiprotocol.py`,
`documentation/0b_packet_information/msi-kb-effectdoc`). Same report family; the doc's field map fits the data.

M-Helper today uses a different command: `0x0C` direct colours (4-byte `{key,R,G,B}` entries, from the Linux
HID patch). In the Stealth A16 capture GG never sends `0x0C`, it uses the effect engine below. On a Titan 18 HX (BIOS
E1824IMS, capture of 2026-12-18) GG streams `0C 00 66 00` frames to the keyboard about 20 times a second instead.

## DANGER: a bad command can kill the backlight for good (cause not confirmed)
msi-perkeyrgb issue #24 (2019, still open): after a config with an effect that had no transitions, the
1038:1122 controller locked on two laptops: no backlight, power LED wrong. Believed stored in the keyboard's
own memory, so it reloads at every boot. EC reset, battery unplug, BIOS flash and SteelSeries Engine all failed.
Their theory (no transitions / 0 ms) is **not proven**: one commenter says SteelSeries Engine itself sends a
transition-less `0B` at startup, and a 2022 user broke theirs with the effects code already removed (plain
`0E` + `09`; partly recovered by saving a profile in SteelSeries GG). So `count >= 1, ms >= 1, total = sum`
is necessary, not known to be sufficient. Send only GG-shaped packets, gated to tested laptops.

## Reports (no report ID; on Windows prepend a 0 byte)
| ID | Type (SET_REPORT wValue) | Size | Role |
|---|---|---|---|
| `0E` | Feature (0x0300) | 524 | key table: base colour, reactive colour, effect id, mode per key |
| `0B` | Feature (0x0300) | 524 | effect definition (one per effect id) |
| `0D` | Output (0x0200) | 64 | commit: `0D 00 02 00`, rest 0 (sent after `0B` and after the `0E` set) |
| `09` | Output (0x0200) | 64 | `09`, rest 0. Seen once, after the reactive tables (reason unknown); msi-perkeyrgb sends it for plain static |

The last byte of `0D`/`09` (0x87, 0x2D, 0x00) always equals byte 63 of the previous 524-byte report:
leftover buffer, not a checksum. Send 0. M-Helper's KLC path only has `HidD_SetFeature` so far; `0D`/`09` need
`HidD_SetOutputReport` (or `WriteFile`) on the same MI_00 interface (output report length not checked yet).

## `0E` key table
`0E 00 <n> 00`, then n entries of 12 bytes, zero-filled to 42 entries, total 524.
Entry: `R G B | rR rG rB | ms LE16 | effect | mode | 00 | key` (key = HID usage).
- mode 1 = static (base colour), 0 = runs effect id, 8 = reactive (base colour, rR rG rB on key press for ms).
- GG sends 4 packets per change, n = 24 / 36 / 42 / 11, always the same key order:
  - 24: `29 2a 2b 2c 2d 2e 2f 30 33 34 35 36 37 38 39 66 e0 e1 e2 e3 e4 e5 e6 f0`
  - 36: `40-46 47 48 49-63`
  - 42: `04-27 3a-3f`
  - 11: `28 31 32 64 87 88 89 8a 8b 90 91`
- ms is `2C 01` (300) on every lit key; GG sends it even when not reactive.
- Off-layout keys (`32 87-8b 90 91`, `47` ScrLk on this layout) vary by step: all zero in Static, mode 1 black in
  Breathing, part of the effect in Wave / Disco / Reactive. Key `48`: effect 6 mode 0 in Static and Disco, effect 0
  mode 0 in Wave, all zero in Reactive. Unexplained; copy GG.
- GG's Static lights Home `4a` and End `4d`, which M-Helper's `0C` key list doesn't carry.

## `0B` effect definition (offsets in the 524-byte report)
| Offset | Field |
|---|---|
| 0x00 | `0B 00` |
| 0x02 | transitions, 8 bytes each, up to 16: `id/# 00 dR dG dB 00 ms LE16`. Entry 0's first byte = effect id, entries 1.. = their index |
| 0x84 | start colour R, G, B: each LE16 = value << 4 (`F0 0F` = 255) |
| 0x8A | `FF 00` |
| 0x8C | wave origin X int16, Y int16 (Wave: -6 / 1034; Disco: 1500 / 650) |
| 0x90 | radiate X LE16, radiate Y LE16 (1 = on); all 0 for breathing |
| 0x94 | wavelength LE16 (Wave 213, Disco 30) |
| 0x96 | transition count |
| 0x98 | total ms LE16 (= sum of transition ms; the key table's ms stays 300 regardless) |
| 0x9A | 1 = inward wave, 0 = outward |

**Delta encoding (checked on all 6 effects):** dX = trunc((target - current) * 16 / ms), signed byte, per ms in
value<<4 units. So a full 0->255 swing needs ms >= 33 (delta 123). GG truncates: slow breathing (1500 ms) gets
delta -2, so red only falls 255 -> ~67, not to black.

## Captured effects
| Step | GG effect | Keys | `0B` |
|---|---|---|---|
| 01 Static white | - | mode 1, base ffffff | none; `0D` commit |
| 02 Breathing red/black | effect 1 | mode 0 | start (255,55,0), 2 x 250 ms, d = (-16,-3,0) then (+16,+3,0) |
| 03 Breathing slow / fastest | effect 1 | (unchanged) | 2 x 1500 ms d=(-2,0,0); fastest 2 x 33 ms d=(-123,-26,0) |
| 04 "Chakra" wave | effect 1 | mode 0 | rainbow: red, +G, -R, +B, -G, +R, -B; 5 x 51 + 45 ms = 300; origin (-6,1034), radiate, len 213, inward |
| 05 "Disco" | effect 0 | mode 0 | same rainbow, 6 x 33 ms = 198; origin (1500,650), len 30, outward (short wavelength = every key a different colour) |
| 06 Reactive green | effect 1 | mode 8, base (d6,1f,d9), react (0a,ff,0e), 300 ms | disco rainbow re-sent as effect 1; commit `09` |
| 08 GG exit | - | - | nothing sent; keyboard keeps the last effect (runs in the keyboard) |

Not captured there: light bar, touchpad light (laptop has neither; touchpad: next section), GG startup traffic, power-on behaviour.

## Touchpad light 1038:1169 (Titan 18 HX, capture of 2026-12-18, steps 05 + 07b)
Feature report (0x0300), 524 bytes: `0C 00 06 00`, then 6 x `{index 0-5, R, G, B}`, rest `00`. GG streams it ~20 times a
second. Entries 0-4 always share one colour and follow the touchpad step; entry 5 keeps pulsing its own green in both
steps (which light that is: unknown). On a GG mode change the device also gets `0B` (zeroed), `0E 00 06 00`
and `0D` packets: not needed for a plain colour, don't send them (see DANGER). Sent from M-Helper since v1.0.43 (all 6 entries one colour), confirmed on the laptop.

## Test build 1.0.35.1 (2026-12-17, branch `test/steelseries-effects`, worktree `..\M-Helper-ssfx`)
Breathing (2 steps, colour -> black -> colour, half 1360 / 680 / 255 ms), Cycle = GG's Disco geometry, Wave = GG's
Chakra geometry (rainbow steps 102x5+90 / 51x5+45 / 33x6). Gated to BIOS `E15FL*`. Sequence: `0B`, `0D`, four `0E`,
`0D`. Static: GG's static tables + `0D` once per run / after an effect, then `0C`. Flat effects (all deltas 0) fall
back to Static. Builders checked byte for byte against this capture at GG's inputs (verify script in the session
scratchpad, not kept). Not run on hardware: send order, `HidD_SetOutputReport` commit, the window.
