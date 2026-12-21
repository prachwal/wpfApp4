# Opcjonalny Tube BBC

## Cel i zakres

Obecny BbcMicroMachine ma jeden Cpu6502. Tube wymaga osobnego procesora, pamięci i ROM.

## Stan

Profil `bbc-b-tube` uruchamia osobny 6502 z 64 KB RAM i ULA Tube. Wymaga lokalnego 2048-bajtowego `roms/bbcmicro/tube6502.rom`. Profil jest dostępny w wyborze maszyn i przez MCP. Zapis stanu obejmuje oba procesory, RAM, ROM i kolejki ULA.

## Ustalenia techniczne

Mapowanie porównano z b-em `src/6502.c`, `src/6502tube.c` i `src/tube.c`. Host dekoduje FEE0–FEFF z ośmioma powtarzanymi rejestrami. Procesor dodatkowy ma ULA pod FEF8–FEFF i 2 KB ROM powtarzane od F000 do FFFF. Odczyt FEF8 wyłącza ROM. Harmonogram wykonuje instrukcje przy stosunku zegarów 3:2 i zachowuje nadwyżkę cykli.

## Zadania

Pozostaje uruchomienie oryginalnego ROM-u Tube z MOS i sprawdzenie w działającej aplikacji. Synchronizacja jest instrukcyjna, bez dokładności pojedynczych faz magistrali.

Kod magistrali znajduje się w `src/Emulation/WpfApp4.Emu.Machines.BbcMicro`, a obsługa sesji w `src/Modules/WpfApp4.Modules.BbcMicro`.

## Odbiór

Testy obejmują FIFO, przerwania, reset ULA, syntetyczny ROM 6502, wymianę przez hosta oraz odtworzenie stanu. Rozruch rzeczywistego ROM-u i wymiana z MOS pozostają do sprawdzenia.

Dodać odpowiednie testy xUnit i sprawdzić funkcję dostępną użytkownikowi przez MCP.

## Źródła

- [Dokumentacja i kod referencyjny](https://github.com/stardot/b-em/tree/master/src)
- [b-em](https://github.com/stardot/b-em/tree/master/src)


