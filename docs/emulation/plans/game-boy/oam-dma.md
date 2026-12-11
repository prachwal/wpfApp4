# Game Boy DMG — OAM DMA

## Cel i zakres

Projekt transferu DMA do OAM uruchamianego rejestrem `FF46`. Obejmuje czas, źródło transferu i arbitraż CPU/magistrali; CGB HDMA jest poza zakresem.

## Stan

częściowo zaimplementowany w `GameBoyBus`: transfer 160 bajtów, blokada CPU i snapshot fazy transferu; test `OamDmaCopies160BytesAndBlocksCpuBusUntilComplete` w `tests/Emulation/WpfApp4.Emu.Machines.GameBoy.Tests/GameBoyMachineTests.cs`. Timing startu i wyjątki magistrali wymagają ROM-ów sprzętowych.

## Projekt

- Zapis do `FF46` ustawia stronę źródłową i uruchamia transfer 160 bajtów do OAM według faz taktów DMG.
- DMA czyta przez ścieżkę magistrali z właściwymi ograniczeniami mapy pamięci; nie kopiuje hostowym `Array.Copy` bez modelu czasu.
- W czasie transferu CPU ma dostęp ograniczony do HRAM zgodnie z zachowaniem DMG. Uzgodnić oddzielnie wyjątki dla instrukcji/odczytów i dostępów PPU, opierając się na testach sprzętowych.
- Powtórny zapis FF46, rozpoczęcie podczas aktywnego transferu, start w różnych fazach oraz konflikt z PPU muszą mieć jawne, testowane reguły.
- Snapshot zawiera stronę, indeks, fazę, stan transferu i dane potrzebne do kontynuacji bez powtórzenia/skoku bajtu.

## Integracja i testy

Testy czasu transferu, bajtów, blokady CPU, źródeł RAM/ROM i przypadków kolizji. OAM DMA zgłasza dostęp do magistrali/arbiterowi zamiast omijać urządzenia źródłowe.

## Źródła i powiązania

- [Pan Docs: OAM DMA transfer](https://gbdev.io/pandocs/OAM_DMA_Transfer.html)
- [Główny plan Game Boya](../2026-12-11-game-boy-plan.md)
