# SCC 8530 / Z8530

## Cel i zakres

Wspólny szeregowy kontroler Zilog 8530 używany w Macintosh Classic, Apple Lisa i Sharp X68000.

## Stan

🟠 Bazowy model asynchroniczny istnieje; tryby synchroniczne i część sygnałów sprzętowych nie są emulowane.

## Implementacja

- Kod: [Scc8530.cs](../../../../../src/Emulation/WpfApp4.Emu.Abstractions/Chips/Scc8530.cs).
- Szczegółowy zakres rejestrów i luk opisują [Macintosh](../../../macintosh-classic.md), [Apple Lisa](../../../apple-lisa.md) i [X68000](../../../x68000.md).
- Testy: [Scc8530Tests.cs](../../../../../tests/Emulation/WpfApp4.Emu.Abstractions.Tests/Scc8530Tests.cs).

## Wybrane źródło porównawcze

- [MAME `z80scc.cpp`](https://github.com/mamedev/mame/blob/master/src/devices/machine/z80scc.cpp) — rejestry i zachowanie kanałów SCC.

## Powiązane materiały

[Inwentarz](../../inventory.md), [checklista](../../checklist.md).
