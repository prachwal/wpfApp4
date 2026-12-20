# SVI — karta 80 kolumn

## Stan

Plan, aktualizacja 2026-12-20.

## Ustalenia

Manual wymienia SV-806 80 Column Cartridge. Nie potwierdzono rejestrów ani mapy VRAM.

Punkty wejścia w projekcie — SviBus.cs i moduł SVI.

## Zadania

Odczytać schemat SV-806 i porównać z MAME lub innym emulatorem, jeżeli istnieje model karty. Ustalić dekoder, ROM, VRAM, zegar i kontroler obrazu. Po ustaleniu mapy dodać opcjonalną kartę i osobne wyjście obrazu.

## Weryfikacja

Test po ustaleniu mapy zapisuje dwa znaki w różnych wierszach, sprawdza adresowanie 80 kolumn i wyłączenie karty. Potwierdzić działanie ROM-u.

## Źródła

- [Indeks sterownika SVI w MAME](https://arcade.vastheman.com/minimaws/sourcefile/svi/svi318.cpp) i [kod magistrali rozszerzeń](https://github.com/mamedev/mame/blob/master/src/devices/bus/svi3x8/expander/expander.cpp). Sam indeks nie potwierdza obsługi SV-701 ani SV-806.

- [Źródło sprzętowe lub emulator referencyjny](https://hansotten.file-hunter.com/uploads/files/ServiceTechnicalManualSVI3x8.pdf)
- [Macierz odbioru](../2026-12-20-new-machines-peripherals-matrix.md)

