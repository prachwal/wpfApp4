# Game Boy DMG — port szeregowy

## Cel i zakres

Projekt rejestrów `SB/SC` i przesyłania szeregowego DMG. Samo emulowanie transferu bitów oraz połączenie dwóch kopii maszyny to różne odpowiedzialności; backend połączenia może powstać po lokalnym transferze.

## Stan

częściowo zaimplementowany w `GameBoySerial`: rejestry SB/SC, wewnętrzny zegar, przerwanie i snapshot. Brak emulacji kabla/link peer; bez peer wejściowe bity są jedynkami. Testy w `tests/Emulation/WpfApp4.Emu.Devices.GameBoy.Tests/JoypadSerialTests.cs`.

## Projekt

- `SB` jest rejestrem przesuwającym, `SC` steruje startem i zegarem. Zewnętrzny zegar może pozostawić transfer oczekujący, aż partner dostarczy impulsy.
- Transfer wewnętrznego zegara przesuwa bity w czasie emulowanym i po zakończeniu zgłasza przerwanie serial. Odczyt/wpis rejestrów w trakcie transferu musi być zdefiniowany przez testy.
- Brak partnera nie może blokować wątku UI ani używać czasu ściennego. Emulowany endpoint loopback/połączenie kopii dodawać przez interfejs transportu z deterministycznym harmonogramem.
- Snapshot zachowuje rejestry, liczbę przesuniętych bitów, pozostały takt i stan linii/partnera, o ile format stanu obejmuje partnera.

## Integracja i testy

Testować transfer obu kierunków, zegar wewnętrzny/zewnętrzny, brak partnera, restart i przerwanie. Najpierw testy lokalne bez sieci; MCP nie otwiera hostowych połączeń bez jawnego kontraktu i zgody użytkownika.

## Źródła i powiązania

- [Pan Docs: serial data transfer](https://gbdev.io/pandocs/Serial_Data_Transfer.html)
- [Główny plan Game Boya](../2026-12-11-game-boy-plan.md)
