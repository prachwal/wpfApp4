# SVI — modem SV-701

## Stan

Plan, aktualizacja 2026-12-20.

## Ustalenia

Manual serwisowy zawiera schemat SV-701. SV-805 wykorzystuje 8250 w obecnym modelu, lecz nie potwierdza to układu SV-701. Brak potwierdzonej mapy portów modemu.

Punkty wejścia w projekcie — SviBus.cs, moduł SVI, wspólny interfejs szeregowy.

## Zadania

Odczytać dekoder i linie ze schematu SV-701; zapisać mapę rejestrów i różnice względem SV-805. Dopiero po ustaleniu układu dodać osobne rozszerzenie i podłączyć transmisję do hosta. Rozstrzygnąć, czy modem wymaga własnego ROM.

## Weryfikacja

Po potwierdzeniu protokołu sprawdzić reset, status linii, TX/RX i brak konfliktu z 0x28–0x2F. Bez schematu nie uznawać gotowości.

## Źródła

- [Indeks sterownika SVI w MAME](https://arcade.vastheman.com/minimaws/sourcefile/svi/svi318.cpp) i [kod magistrali rozszerzeń](https://github.com/mamedev/mame/blob/master/src/devices/bus/svi3x8/expander/expander.cpp). Sam indeks nie potwierdza obsługi SV-701 ani SV-806.

- [Źródło sprzętowe lub emulator referencyjny](https://hansotten.file-hunter.com/uploads/files/ServiceTechnicalManualSVI3x8.pdf)
- [Macierz odbioru](../2026-12-20-new-machines-peripherals-matrix.md)

