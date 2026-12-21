# CreatiVision — Serial & Parallel I/O

## Stan

Zaimplementowano opcjonalny port równoległy PIA. Szczegóły połączenia szeregowego pozostają niepotwierdzone.

## Ustalenia

Relacja z analizy sprzętu wskazuje PIA 6821, port B i adresy E800/E801. Mapa pamięci podaje zakres E800–EFFF. Implementacja przyjmuje lustrzane rejestry według A0. Port udostępnia kierunek każdego bitu i wejścia przez MCP oraz panel urządzenia. Połączenia linii sterujących i sposób realizacji transmisji szeregowej wymagają dalszej dokumentacji.

Punkty wejścia w projekcie — CreatiVisionBus i moduł CreatiVision.

## Zadania

Potwierdzić pełny schemat dekodera i połączenia linii sterujących oraz transmisji szeregowej.

## Weryfikacja

Testy sprawdzają mapę adresów, kierunek bitów, reset i odtworzenie stanu. Po ustaleniu połączeń zweryfikować sygnały gotowości i transmisję szeregową.

## Źródła

- [Źródło sprzętowe lub emulator referencyjny](https://www.classic-consoles-center.at/creativision/the-creativision-cassette-storage-module)
- [Analiza interfejsu I/O](https://www.madrigaldesign.it/forum/viewtopic.php?f=10&t=137)
- [Mapa pamięci](https://www.madrigaldesign.it/forum/viewtopic.php?f=13&t=16)
- [Macierz odbioru](../2026-12-20-new-machines-peripherals-matrix.md)

