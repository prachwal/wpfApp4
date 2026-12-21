# SVI — zapis kasety

## Stan

Zaimplementowano rejestrację PC5 przy PC4=0, również przez komendy bitowe PPI, eksport i odtwarzanie PCM WAV oraz zachowanie stanu. Lokalny BIOS wykonał CSAVE, CLOAD i RUN zapisanego programu. Nagrywanie ustawia aktywny niski sygnał gotowości na PA6.

## Ustalenia

Port 0x9A PPI, PC4 aktywne niskim poziomem steruje silnikiem. PC5 jest wyjściem danych. Potwierdzić polaryzację na schemacie SV-318/328.

Punkty wejścia w projekcie — SviBus.Write, _ppiPortCOut; SviCassetteDeck.

## Zadania

W przejściu zapisu portu C i komend bit set/reset 0x9B rejestrować znaczniki cykli zboczy PC5. Wstrzymywać zapis przy PC4=1. Przy zapisie pliku przeliczyć zbocza na PCM WAV, zachować fazę w stanie.

## Weryfikacja

Testy sprawdzają odstępy zboczy, brak danych przy PC4=1, odtworzenie pozycji WAV oraz CSAVE/CLOAD z lokalnym BIOS-em. Skrypt `scripts/check-svi-tape-mcp.py` potwierdza montowanie i CLOAD pliku WAV przez MCP.

## Źródła

- [Indeks sterownika SVI w MAME](https://arcade.vastheman.com/minimaws/sourcefile/svi/svi318.cpp) i [kod magistrali rozszerzeń](https://github.com/mamedev/mame/blob/master/src/devices/bus/svi3x8/expander/expander.cpp). Sam indeks nie potwierdza obsługi SV-701 ani SV-806.

- [Źródło sprzętowe lub emulator referencyjny](https://hansotten.file-hunter.com/uploads/files/ServiceTechnicalManualSVI3x8.pdf)
- [Macierz odbioru](../2026-12-20-new-machines-peripherals-matrix.md)

