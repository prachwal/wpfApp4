# Atom — zapis kasety

## Stan

Zaimplementowano rejestrację PC0/PC1 do WAV, sterowanie w sesji i przyciski zapisu. Stan rejestratora i faza generatora są zachowywane w stanie maszyny. Lokalny test ROM sprawdza zapis bloku przez `*SAVE`, wyzerowanie pamięci i odczyt przez `*LOAD` z nagranego WAV.

## Ustalenia

W referencji emulacji Atom wyjście PC0 && !(PC1 && !hz2400) bramkuje generator 2,4 kHz. Port PPI C ma adres B002. PC4/PC5 służą do odczytu.

Punkty wejścia w projekcie — AtomBus.Write, _ppiPortC, AtomCassetteDeck.

## Zadania

Rejestrować zbocza przy zapisie B002 i sterowaniu bitowym PPI. Zachować fazę generatora i pozycję zapisu w snapshot. Eksportować PCM WAV przez panel kasety po jawnej operacji zapisu.

## Weryfikacja

Testy sprawdzają bramkowanie PC0/PC1, przerwanie zapisu stanem oraz zapis i odczyt bloku przez lokalny ROM. Test ROM pomija się, gdy plik `roms/atom/basic.rom` jest niedostępny.

## Źródła

- [Źródło sprzętowe lub emulator referencyjny](https://docs.rs/emu198x-machine-acorn-atom/latest/src/emu198x_machine_acorn_atom/lib.rs.html)
- [Atomic Theory and Practice — polecenia kasety](https://vintagecomputer.net/fjkraan/comp/atom/atap/atap03.html)
- [Macierz odbioru](../2026-12-20-new-machines-peripherals-matrix.md)

