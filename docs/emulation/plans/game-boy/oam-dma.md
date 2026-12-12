# Game Boy DMG — OAM DMA

## Cel i zakres

Projekt transferu DMA do OAM uruchamianego rejestrem `FF46`. Obejmuje czas, źródło transferu i arbitraż CPU/magistrali; CGB HDMA jest poza zakresem.

## Stan

częściowo zaimplementowany w `GameBoyBus`: transfer 160 bajtów, blokada OAM i magistrali źródła (VRAM albo zewnętrznej) oraz snapshot fazy transferu; testy `OamDmaCopies160BytesAndBlocksCpuBusUntilComplete` i `OamDmaFromVramLeavesRomWramAndIoReadable` w `tests/Emulation/WpfApp4.Emu.Machines.GameBoy.Tests/GameBoyMachineTests.cs`. Testy czasowe startu i restartu DMA (Mooneye `oam_dma*`) nie przechodzą; bajt widziany przy kolizji nie jest emulowany (zwracane `$FF`).

## Projekt

- Zapis do `FF46` ustawia stronę źródłową i uruchamia transfer 160 bajtów do OAM według faz taktów DMG.
- DMA czyta przez ścieżkę magistrali z właściwymi ograniczeniami mapy pamięci; nie kopiuje hostowym `Array.Copy` bez modelu czasu.
- W czasie transferu CPU traci OAM i magistralę, z której czyta DMA; druga magistrala, rejestry i HRAM działają. Uzgodnić oddzielnie wyjątki dla instrukcji/odczytów i dostępów PPU, opierając się na testach sprzętowych.
- Powtórny zapis FF46, rozpoczęcie podczas aktywnego transferu, start w różnych fazach oraz konflikt z PPU muszą mieć jawne, testowane reguły.
- Snapshot zawiera stronę, indeks, fazę, stan transferu i dane potrzebne do kontynuacji bez powtórzenia/skoku bajtu.

## Integracja i testy

Testy czasu transferu, bajtów, blokady CPU, źródeł RAM/ROM i przypadków kolizji. OAM DMA zgłasza dostęp do magistrali/arbiterowi zamiast omijać urządzenia źródłowe.

## Źródła i powiązania

- [Pan Docs: OAM DMA transfer](https://gbdev.io/pandocs/OAM_DMA_Transfer.html)
- [Główny plan Game Boya](../2026-12-11-game-boy-plan.md)
