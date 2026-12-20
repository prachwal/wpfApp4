# Opcjonalny Jasmin Oric

## Cel i zakres

OricBus emuluje Microdisc Wd1793 pod 0310–031F. Jasmin jest osobnym wariantem interfejsu.

## Stan

Zaimplementowano wybór Jasmin, mapowanie rejestrów i pamięci, cztery napędy oraz zapis stanu. Testy magistrali i przełączenie rozszerzenia przez MCP przeszły. Rozruch DOS wymaga jeszcze weryfikacji z rzeczywistym ROM-em i dyskiem.

Rozszerzenie wymaga lokalnego pliku `roms/oric/jasmin.rom` o rozmiarze 2048 bajtów w katalogu aplikacji. Test interfejsu użył tymczasowego ROM-u wypełnionego zerami.

## Ustalenia techniczne

Oricutron jasmin_read/write w disk.c mapuje WD 03F4–03F7, stronę 03F8, reset 03F9, overlay 03FA, ROMDIS 03FB, wybór napędu 03FC–03FF. DRQ steruje IRQ CPU, INTRQ callback jest pusty.

## Zadania

Zweryfikować reset i linie IRQ z dokumentacją sprzętu, gdyż kod Oricutron pozostawia reset niepełny.

Kod magistrali znajduje się w `src/Emulation/WpfApp4.Emu.Machines.Oric`, a obsługa sesji w `src/Modules/WpfApp4.Modules.Oric`.

## Odbiór

Test wszystkich rejestrów, wyboru czterech napędów i overlay. Boot ROM Jasmin i odczyt sektora.

Dodać odpowiednie testy xUnit i sprawdzić funkcję dostępną użytkownikowi przez MCP.

## Źródła

- [Dokumentacja i kod referencyjny](https://raw.githubusercontent.com/pete-gordon/oricutron/master/disk.c)
- [Oricutron](https://github.com/pete-gordon/oricutron)


