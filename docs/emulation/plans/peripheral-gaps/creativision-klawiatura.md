# CreatiVision — klawiatura BASIC

## Stan

Zaimplementowano wybór banków PA0–PA3, klawisze, modyfikatory i zwalnianie klawiszy według funkcji read_keyboard MAME. Lokalny BIOS uruchomił kartridż diagnostyczny, który potwierdził odczyt F i zwolnienie klawisza. Próba z ROM BASIC pozostaje do wykonania.

## Ustalenia

MAME INPUT_PORTS_START(crvision) definiuje aktywne nisko wejścia PA1.0 itd. Przykładowo PA1.0 bit 1 to F. MAME rozróżnia wariant manager z macierzą Y.0 itd.

Punkty wejścia w projekcie — CreatiVisionBus.ReadPia, SetKey, TypeText w sesji modułu.

## Zadania

Zaimplementować wybór wiersza zgodnie z funkcjami odczytu PIA w MAME, zachować oddzielne wejścia joysticków i wariantów klawiatur. Podłączyć SetKey/TypeText do modułu i zwalniać klawisze po utracie fokusu.

## Weryfikacja

Test CPU uruchamia kartridż i sprawdza F oraz zwolnienie przez PIA. Sprawdzić SHIFT, RETURN i wpisanie CLOAD w BASIC po uzyskaniu obrazu kartridża.

## Źródła

- [Źródło sprzętowe lub emulator referencyjny](https://github.com/mamedev/mame/blob/master/src/mame/vtech/crvision.cpp)
- [Mapowanie kartridży w MAME](https://github.com/mamedev/mame/blob/master/src/devices/bus/crvision/rom.cpp)
- [Macierz odbioru](../2026-12-20-new-machines-peripherals-matrix.md)

