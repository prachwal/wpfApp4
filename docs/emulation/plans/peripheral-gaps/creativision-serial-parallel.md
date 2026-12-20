# CreatiVision — Serial & Parallel I/O

## Stan

Plan, aktualizacja 2026-12-20.

## Ustalenia

Opis opakowania CSM wymienia Serial & Parallel I/O za rozszerzeniem pamięci. MAME crvision.cpp nie stanowi dowodu mapy rejestrów tego interfejsu. Dostępność urządzenia pozostaje niepotwierdzona.

Punkty wejścia w projekcie — CreatiVisionBus i moduł CreatiVision.

## Zadania

Poszukać schematu interfejsu i dokumentacji dekodera. Po potwierdzeniu adresów dodać opcjonalną kartę, stan rejestrów i połączenie z hostem. Bez schematu nie implementować arbitralnej mapy.

## Weryfikacja

Po uzyskaniu dokumentacji testować dekodowanie adresów, reset, sygnały gotowości i pętlę zwrotną. Potwierdzić brak wpływu na PIA konsoli.

## Źródła

- [Źródło sprzętowe lub emulator referencyjny](https://www.classic-consoles-center.at/creativision/the-creativision-cassette-storage-module)
- [Macierz odbioru](../2026-12-20-new-machines-peripherals-matrix.md)

