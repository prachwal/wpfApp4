# RTC Ricoh RP5C15

## Cel i zakres

Zegar czasu rzeczywistego i rejestry kalendarza w X68000.

## Stan

🟠 Model rejestrów BCD, banków i taktowania CPU istnieje; alarm, CLKOUT i rejestr testowy nie są emulowane.

## Implementacja i dowody

- Kod: [X68000Rtc.cs](../../../../../../src/Emulation/WpfApp4.Emu.Machines.X68000/X68000Rtc.cs).
- Mapa adresów, rejestrów i testy ROM-free: [x68000.md](../../../../x68000.md).

## Wybrane źródło porównawcze

- [MAME `x68k.cpp`](https://github.com/mamedev/mame/blob/master/src/mame/sharp/x68k.cpp) — banki i dekodowanie układu w maszynie.

## Powiązane materiały

[Indeks X68000](../README.md), [checklista](../../../checklist.md).
