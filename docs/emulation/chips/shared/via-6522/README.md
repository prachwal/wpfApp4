# VIA 6522

## Cel i zakres

Karta wspólnego modelu VIA 6522 używanego przez VIC-20, PET, 1541, Macintosh i Apple Lisa.

## Stan

🟠 Implementacja jest szeroka; ograniczenia fazy licznika i SR są opisane poniżej. Zgodność potwierdzono tylko dla wskazanych testów referencyjnych.

## Implementacja i dowody

- Kod: [Via6522.cs](../../../../../src/Emulation/WpfApp4.Emu.Devices.MosTechnology/Via6522/Via6522.cs), [stan układu](../../../../../src/Emulation/WpfApp4.Emu.Devices.MosTechnology/Via6522/Via6522State.cs).
- Testy: [Vic20ReferenceProgramTests.cs](../../../../../tests/Emulation/WpfApp4.Emu.Machines.Vic20.Tests/Vic20ReferenceProgramTests.cs); wyniki `viavarious` i `via_sr` opisuje [inwentarz](../../inventory.md#via-6522-zgodność-z-wzorcem).
- Uwzględniono timery, przerwania, porty, rejestr przesuwny oraz fazowanie dostępu CPU i urządzenia.

## Ograniczenia

Nieuruchomione programy referencyjne `via_wrap`, `via_pb7`, `via_defaults`, `via_t1irqack`, `via_t1crash`, `via_mapping` i warianty `exp`. Snapshot nie zachowuje oczekującego półkroku SR. Wyników VIC-20 nie należy traktować jako pełnego potwierdzenia wszystkich maszyn i odmian VIA.

## Wybrane źródła porównawcze

- [VICE `viacore.c`](https://github.com/VICE-Team/svn-mirror/blob/main/vice/src/core/viacore.c) — referencyjny rdzeń VIA emulatora VICE.
- [MAME `6522via.cpp`](https://github.com/mamedev/mame/blob/master/src/devices/machine/6522via.cpp) — druga implementacja do porównania faz, timerów i SR.

## Powiązane materiały

[Inwentarz](../../inventory.md), [checklista](../../checklist.md).
