# Atom — zapis kasety

## Stan

Zaimplementowano rejestrację PC0/PC1 do WAV, sterowanie w sesji i przyciski zapisu. Stan rejestratora i faza generatora są zachowywane w stanie maszyny. Test pełnego SAVE/LOAD z ROM pozostaje do wykonania.

## Ustalenia

W referencji emulacji Atom wyjście PC0 && !(PC1 && !hz2400) bramkuje generator 2,4 kHz. Port PPI C ma adres B002. PC4/PC5 służą do odczytu.

Punkty wejścia w projekcie — AtomBus.Write, _ppiPortC, AtomCassetteDeck.

## Zadania

Rejestrować zbocza przy zapisie B002 i sterowaniu bitowym PPI. Zachować fazę generatora i pozycję zapisu w snapshot. Eksportować PCM WAV przez panel kasety po jawnej operacji zapisu.

## Weryfikacja

Test PC0=0 daje ciszę, PC0=1/PC1=0 stały poziom, PC0=1/PC1=1 przebieg 2,4 kHz. Sprawdzić SAVE/LOAD i przerwanie zapisu stanem.

## Źródła

- [Źródło sprzętowe lub emulator referencyjny](https://docs.rs/emu198x-machine-acorn-atom/latest/src/emu198x_machine_acorn_atom/lib.rs.html)
- [Macierz odbioru](../2026-12-20-new-machines-peripherals-matrix.md)

