C:\BENCH - benchmarks for comparing emulated and real PCs

BENCHALL   runs DHRY8 (Dhrystone 2.1, 8086 code) -> RESULT.TXT. Works on 8088 and 8086.
BENCH286   runs DHRY2 (Dhrystone 2.1, 286 code) -> RESULT286.TXT. Only 286 and newer.
SPEEDCOM   Landmark System Speed Test v2.00 (1990). Screen only: start it and read the
           screen (Esc to quit). Reports MHz-equivalent and a multiple of a stock 4.77 MHz XT.
           Not on the disk unless it was fetched with tools/bench/fetch-landmark.sh.

DHRY*: Dhrystone 2.1 (R. P. Weicker, public domain). It runs for 364 BIOS ticks (about 20 s) and
counts the runs; ticks are read from 0040:006C (18.2065 Hz), so resolution is about 0.3 %.
Dhrystones/s = runs * 18.2065 / ticks; DMIPS = Dhrystones/s / 1757 (VAX 11/780).

Published numbers (for comparison, see docs/emulation/benchmarks.md):
  Dhrystone, IBM PC/XT 4.77 MHz 8088 (Dhrystone 1.x, various compilers): about 260-400 /s
  Dhrystone, IBM PC/AT 6 MHz 286 (Dhrystone 1.x, various compilers):  about 960-1250 /s
  Landmark, 6 MHz AT vs stock XT: 3.0x (XT = 1.0x, "2.0 MHz")
