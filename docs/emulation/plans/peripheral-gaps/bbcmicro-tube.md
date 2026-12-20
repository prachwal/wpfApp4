# Opcjonalny Tube BBC

## Cel i zakres

Obecny BbcMicroMachine ma jeden Cpu6502. Tube wymaga osobnego procesora, pamięci i ROM.

## Stan

Plan. Aktualizacja 2026-12-20.

## Ustalenia techniczne

W b-em zbadać ULA Tube i cztery kanały host/parasite. Potwierdzić mapowanie hosta FEE0–FEEF i mapę rejestrów procesora dodatkowego przed implementacją.

## Zadania

Dodać FIFO i rejestry sterujące Tube, osobną instancję CPU z pamięcią oraz reset i przerwania. Ustalić taktowanie z b-em i dokumentacją Acorn. Zapisać oba CPU i kolejki.

Kod magistrali znajduje się w `src/Emulation/WpfApp4.Emu.Machines.BbcMicro`, a obsługa sesji w `src/Modules/WpfApp4.Modules.BbcMicro`.

## Odbiór

Test pełnego/pustego FIFO, przerwań i resetu; uruchomienie ROM procesora dodatkowego i wymiana z MOS.

Dodać odpowiednie testy xUnit i sprawdzić funkcję dostępną użytkownikowi przez MCP.

## Źródła

- [Dokumentacja i kod referencyjny](https://github.com/stardot/b-em/tree/master/src)
- [b-em](https://github.com/stardot/b-em/tree/master/src)


