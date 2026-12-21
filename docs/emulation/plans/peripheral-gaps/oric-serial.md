# Weryfikacja rozszerzenia szeregowego Oric

## Wynik

Oricutron udostępnia opcjonalną ACIA pod `031C–031F` dla Oric i Atmos oraz Telestrata, także z kontrolerami dysków. MAME stosuje tę samą mapę dla ACIA. Projekt używa wspólnego MOS 6551 i łączy jego IRQ z VIA oraz kontrolerem dysku.

Odczyt rejestru statusu potwierdza IRQ ACIA. Odczyt danych kasuje stan odbioru. Odczyt diagnostyczny `Peek` zachowuje stan przerwania.

## Weryfikacja

Test `OricSerialTests` sprawdza transmisję w pętli, odczyt danych i współistnienie przerwania Microdisc. Port szeregowy pozostaje dostępny przez istniejący panel i narzędzia MCP. Testy obejmują model opcjonalnej ACIA w emulatorze, a szczegóły fizycznej karty dla każdej wersji Oric wymagają dokumentacji konkretnego urządzenia.

## Źródła

- [Oricutron — ACIA](https://github.com/pete-gordon/oricutron/blob/master/6551.c)
- [Oricutron — instrukcja](https://github.com/pete-gordon/oricutron/blob/master/Oricutron.guide)
- [MAME — mapa Oric](https://github.com/mamedev/mame/blob/master/src/mame/tangerine/oric.cpp)
- [Dokumentacja MOS 6551](https://www.princeton.edu/~mae412/HANDOUTS/Datasheets/6551_acia.pdf)
