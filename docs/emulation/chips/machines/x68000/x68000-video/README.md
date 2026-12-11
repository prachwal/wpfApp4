# X68000: wideo i TVRAM

## Cel i zakres

Karta tekstowego/diagnostycznego renderera i częściowej obsługi TVRAM X68000.

## Stan

🟠 Renderer bitmapowy działa; 🔴 brak pełnej grafiki sprzętowej, kompozycji GVRAM, znaków CGROM i timingów CRTC.

## Implementacja i dowody

- Kod: [X68000TextVideo.cs](../../../../../../src/Emulation/WpfApp4.Emu.Machines.X68000/X68000TextVideo.cs), CRTC/rejestry i mapowanie TVRAM: [X68000Bus.cs](../../../../../../src/Emulation/WpfApp4.Emu.Machines.X68000/X68000Bus.cs).
- Testy ROM-free oraz szczegółowy rejestr: [x68000.md](../../../../x68000.md).

## Wybrane źródło porównawcze

- [MAME `x68k_crtc.cpp`](https://github.com/mamedev/mame/blob/master/src/mame/sharp/x68k_crtc.cpp) — mapowanie rejestrów i timing do porównania.

## Powiązane materiały

[Indeks X68000](../README.md), [checklista](../../../checklist.md).
