# Einstein 256 — wariant drukarki

## Stan

Plan, aktualizacja 2026-12-20.

## Zakres

Dokumentacja projektu zaznacza brak odrębnego okablowania drukarki 256K. Standardowy TC-01 używa PIO.

## Pliki i implementacja

Obszar zmian: EinsteinBus.cs; Modules.Einstein.

`EinsteinBus.Serial.cs.PrintByte` emituje bajt i impuls `Pio.SetStrobe(0, ...)`. `EinsteinBus.In` ustawia `PortBInput` dla BUSY/ACK. Dokumentacja projektu wskazuje różne połączenia modelu 256K.

- [ ] Porównać warianty `einstein.cpp` MAME i schemat 256K. Dokładne połączenia 256K wymagają potwierdzenia na schemacie.
- [ ] Po potwierdzeniu rozdzielić mapowanie i polaryzację sygnałów w `EinsteinBus` według `Extended256k`. Zachować stan PIO przy restore.
- [ ] Dwa diagnostyczne ROM-y sprawdzają kolejność bajtów, BUSY i ACK; MCP `printer_raw` porównuje wydruk.

## Odbiór

- [ ] Diagnostyczny ROM drukuje w obu profilach; sprawdzić BUSY/ACK przez MCP.

## Źródła

- [Kod emulatora](https://github.com/mamedev/mame/blob/master/src/mame/tatung/einstein.cpp)
- [Dokumentacja sprzętowa](https://markfixesstuff.com/wp-content/uploads/2026/11/Tatung_Einstein_TC-01_Hardware_Manual.pdf)

