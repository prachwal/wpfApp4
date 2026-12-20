# Opcjonalna magistrala 1 MHz BBC

## Cel i zakres

BbcMicroBus dekoduje SHEILA FE00–FEFF. Brak podłączanych urządzeń magistrali 1 MHz.

## Stan

Plan. Aktualizacja 2026-12-20.

## Ustalenia techniczne

Acorn opisuje FRED FC00–FCFF i JIM FD00–FDFF. Porównać w b-em mapowanie i zwalnianie cykli dostępu. Wybrać konkretną kartę do pierwszego testu.

## Zadania

Dodać dekodowanie FRED/JIM do BbcMicroBus i podłączyć jedno udokumentowane urządzenie. Określić zachowanie odczytu bez urządzenia i synchronizację CPU 2 MHz z magistralą.

Kod magistrali znajduje się w `src/Emulation/WpfApp4.Emu.Machines.BbcMicro`, a obsługa sesji w `src/Modules/WpfApp4.Modules.BbcMicro`.

## Odbiór

Program 6502 odczytuje i zapisuje rejestry karty, sprawdza izolację adresów i czas dostępu.

Dodać odpowiednie testy xUnit i sprawdzić funkcję dostępną użytkownikowi przez MCP.

## Źródła

- [Dokumentacja i kod referencyjny](https://www.retroisle.com/others/acornbbc/techdetail.php)
- [b-em](https://github.com/stardot/b-em/tree/master/src)


