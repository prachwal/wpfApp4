# CreatiVision — zapis kasety

## Stan

MAME crvision.cpp potwierdza PA7 jako wyjście danych i PA6 jako sterowanie silnikiem aktywne nisko. Zaimplementowano zapis sygnału do WAV, sterowanie w sesji i zachowanie stanu. Próba z ROM i rzeczywistym plikiem pozostaje do wykonania.

## Ustalenia

MAME crvision.cpp opisuje PIA pod 0x1000–0x1003 i wejścia kasety. Obecny PA6 steruje silnikiem, PA7 jest wejściem. Wyjście CSM wymaga weryfikacji schematu.

Punkty wejścia w projekcie — CreatiVisionBus.WritePia, CreatiVisionTape.

## Zadania

Ustalić wyjściowy pin i polaryzację na schemacie CSM. W WritePia śledzić stan pinów po uwzględnieniu DDR, zapisywać zbocza podczas pracy silnika i eksportować WAV. Zachować stan w snapshot.

## Weryfikacja

Program 6502 ustawia DDR i przełącza potwierdzony pin. Sprawdzić brak zapisu przy zatrzymanym silniku, WAV i wznowienie stanu.

## Źródła

- [Źródło sprzętowe lub emulator referencyjny](https://www.8bit-homecomputermuseum.at/repair/creativision_datasette_interface/Creativision_datasette_interface.html)
- [Macierz odbioru](../2026-12-20-new-machines-peripherals-matrix.md)

