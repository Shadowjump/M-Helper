M-Helper 1.0.36.1 - test build: SteelSeries front lightbar (1038:114B / 1038:1161)
===================================================================================

What is in it:
- v1.0.36, plus a "Front Lightbar" card in the Keyboard RGB window, written
  by Dinesh-Saripalli (PR #12).
- 1038:114B (Raider GE68HX / GE78HX, 53 LEDs): tested by Dinesh on a GE68HX.
- 1038:1161 (Raider 18 HX, 4 zones): uses the same bytes as the Linux kernel
  driver, but nobody has tried it from M-Helper yet. Raider 18 owners: this
  is the part we need you for.
- Off / Static / Match Keyboard, 8 colours + Custom Color, brightness.
  It only sends plain colours (no effects), and it never touches the lightbar
  until you click something in that card.

Please don't let M-Helper update itself until you have told us how it went.

Before you start
----------------
1. Exit any M-Helper that is running (tray icon -> Exit).
2. Exit SteelSeries GG completely (tray icon -> Exit). It overrides the colours.
3. Unzip this folder anywhere and run the M-Helper.exe inside it.
4. If "Autostart (no UAC)" is on, switch it off and on again in this build,
   otherwise your old copy starts after a restart and step E fails.

What to test (about 10 minutes)
-------------------------------
Open "Keyboard RGB" from the main M-Helper window.

A. Is there a "FRONT LIGHTBAR" card at the bottom? If not, stop here and send
   the hardware report (step F).

B. Click Static, then a few colours. Does the WHOLE lightbar change, every
   segment, left to right? Is any part left dark or in the old colour?

C. Click white. Does it look white, or tinted (blue / green / pink)?

D. Brightness: drag the slider down and up. Off: does the bar go dark?
   Match Keyboard: change the keyboard colour above. Does the bar follow?

E. Restart the laptop (and, separately, sleep and wake it). Does the bar come
   back in your colour once M-Helper starts?

F. Tray icon -> right-click -> Save Hardware Report... It should list a
   "Lightbar" line. Paste it on pastebin.com and send the link.

Tell us what you saw for A-F. A photo of the bar helps if something looks off.

Going back: exit this build, start your normal M-Helper. Nothing is stored
in the lightbar itself, so a restart with SteelSeries GG puts GG's lighting back.
