# Zapis dysków Microdisc

## Cel i zakres

OricBus ma Wd1793 i dwie pozycje dysków. OricDiskImage otwiera obrazy do odczytu.

## Stan

Wdrożono zapis RAW i ORICDISK z ochroną konfliktów. MFM_DISK pozostaje tylko do odczytu. Test obrazu ORICDISK sprawdza ponowne otwarcie i konflikt pliku. Test ROM i przerwanego transferu pozostają do wykonania.

## Ustalenia techniczne

Oricutron disk.c rozdziela obraz dysku, modyfikację sektorów i zapis obrazu. Microdisc dekoduje WD pod 0310–0313, sterowanie pod 0314 i status DRQ pod 0318.

## Zadania

Dodać bufor zapisywalnego obrazu DSK i aktualizację sektorów po kompletnym transferze. W sesji zastosować jawny zapis i ochronę konfliktów pliku. Zachować stan bufora w snapshotach.

Kod magistrali znajduje się w `src/Emulation/WpfApp4.Emu.Machines.Oric`, a obsługa sesji w `src/Modules/WpfApp4.Modules.Oric`.

## Odbiór

Program 6502 zapisuje sektor, odczytuje go i porównuje po ponownym otwarciu DSK. Sprawdzić write protect i przerwany transfer.

Dodać odpowiednie testy xUnit i sprawdzić funkcję dostępną użytkownikowi przez MCP.

## Źródła

- [Dokumentacja i kod referencyjny](https://raw.githubusercontent.com/pete-gordon/oricutron/master/disk.c)
- [Oricutron](https://github.com/pete-gordon/oricutron)


