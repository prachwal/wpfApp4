# Zapis kasety Oric

## Cel i zakres

OricBus i OricMachine odtwarzają TAP przez VIA CB1; sesja LoadTape montuje dane wejściowe.

## Stan

Częściowo wdrożone. Sygnał PB7 jest rejestrowany przy aktywnym PB6 i eksportowany do WAV. Obsługiwany jest odczyt wyeksportowanego PCM WAV. Snapshot zawiera stan rejestratora. Dekodowanie zapisu do TAP i test CSAVE/CLOAD z ROM pozostają do wykonania.

## Ustalenia techniczne

Oricutron obsługuje VIA i taśmę jako impulsy. W kodzie referencyjnym sprawdzić zapis wyjścia CB2 oraz sterowanie silnikiem PB6. Ramki TAP mają bit startu, dane, parzystość i stop.

## Zadania

Przechwycić zbocza wyjścia VIA w czasie emulowanym, dekodować ramki, buforować zapis TAP. Dodać jawny zapis w OricEmulatorSession i stan dekodera przy snapshotach.

Kod magistrali znajduje się w `src/Emulation/WpfApp4.Emu.Machines.Oric`, a obsługa sesji w `src/Modules/WpfApp4.Modules.Oric`.

## Odbiór

SAVE z ROM Oric, ponowny CLOAD i porównanie RAM, wyłączony silnik oraz błędna parzystość.

Dodać odpowiednie testy xUnit i sprawdzić funkcję dostępną użytkownikowi przez MCP.

## Źródła

- [Dokumentacja i kod referencyjny](https://github.com/pete-gordon/oricutron)
- [Oricutron](https://github.com/pete-gordon/oricutron)


