# Game Boy DMG — kartridż i kontrolery banków

## Cel i zakres

Projekt parsowania Game Pak, dekodowania nagłówka i kontrolerów banków (MBC). Kartridż wystawia okna ROM/RAM i opcjonalne linie zegara; maszyna nie zna szczegółów konkretnego MBC.

## Stan

częściowo zaimplementowany w `GameBoyCartridge`: ROM-only, MBC1/2/3/5, RAM, MBC3 RTC, rumble i API snapshot/battery; 16 testów w `tests/Emulation/WpfApp4.Emu.Devices.GameBoy.Tests/CartridgeTests.cs`. Integracja pliku baterii z ochroną `MediaLocks`/`MediaFileVersion` pozostaje do ukończenia w module UI.

## Projekt

- Parser waliduje Nintendo logo/header checksum, typ kartridża, rozmiary ROM/RAM i deklarowane funkcje; raportuje niespójny/truncated obraz zamiast indeksować poza bufor.
- Interfejs kartridża obsługuje odczyt/zapis z zakresu cartridge i stan snapshotu. Osobne implementacje dla ROM-only, MBC1, MBC2, MBC3 oraz MBC5 dodawać etapami według oficjalnych typów.
- MBC1: bankowanie ROM/RAM, tryby, reguły banku zero i maskowanie zależne od rozmiaru. MBC2: RAM 4-bit i dekodowanie A8. MBC3: wybór RAM/RTC, zatrzask RTC i postęp czasu. MBC5: 9-bitowy bank ROM oraz RAM bank.
- ROM jest read-only; RAM kartridża ma jawne zasilanie i bankowanie. Bateria zapisuje jedynie dane trwałe, z ochroną `MediaLocks` i `MediaFileVersion`; plik zmieniony zewnętrznie nie może zostać nadpisany.
- Ograniczenia rozmiaru obrazu i alokacji muszą być jawne. Nie pobierać ROM-ów ani baz danych kartridży z sieci.

## Integracja i testy

Testy syntetycznych obrazów nagłówków, typów/rozmiarów, mapowania banków, RAM-u, RTC i błędnych plików. Testy nośników sprawdzają lock, konflikt pliku oraz zapis przy wysunięciu. Pakiety komercyjnych ROM-ów pozostają lokalne.

## Źródła i powiązania

- [Pan Docs: cartridge header](https://gbdev.io/pandocs/The_Cartridge_Header.html)
- [Pan Docs: MBCs](https://gbdev.io/pandocs/MBCs.html)
- [Główny plan Game Boya](../2026-12-11-game-boy-plan.md)
