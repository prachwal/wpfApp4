# SVI — zapis kasety

## Stan

Zaimplementowano rejestrację PC5 przy PC4=0, również przez komendy bitowe PPI, oraz eksport WAV i zachowanie stanu. Test CLOAD z ROM pozostaje do wykonania.

## Ustalenia

Port 0x9A PPI, PC4 aktywne niskim poziomem steruje silnikiem. PC5 jest wyjściem danych. Potwierdzić polaryzację na schemacie SV-318/328.

Punkty wejścia w projekcie — SviBus.Write, _ppiPortCOut; SviCassetteDeck.

## Zadania

W przejściu zapisu portu C i komend bit set/reset 0x9B rejestrować znaczniki cykli zboczy PC5. Wstrzymywać zapis przy PC4=1. Przy zapisie pliku przeliczyć zbocza na PCM WAV, zachować fazę w stanie.

## Weryfikacja

Program zapisuje 0x55 i 0xAA przy PC4=0; sprawdzić odstępy zboczy oraz brak danych przy PC4=1. Odtworzyć WAV i wykonać CLOAD.

## Źródła

- [Indeks sterownika SVI w MAME](https://arcade.vastheman.com/minimaws/sourcefile/svi/svi318.cpp) i [kod magistrali rozszerzeń](https://github.com/mamedev/mame/blob/master/src/devices/bus/svi3x8/expander/expander.cpp). Sam indeks nie potwierdza obsługi SV-701 ani SV-806.

- [Źródło sprzętowe lub emulator referencyjny](https://hansotten.file-hunter.com/uploads/files/ServiceTechnicalManualSVI3x8.pdf)
- [Macierz odbioru](../2026-12-20-new-machines-peripherals-matrix.md)

