# Etap 3: Brakujące układy 8-bitowe (wideo, dźwięk i I/O)

## Cel i zakres

Dodanie dem i trybów obrazu dla brakujących układów 8-bitowych (VIC-20, Plus/4, ZX Spectrum, Sinclair QL, Kaypro, SuperPET) oraz rozbudowa układów posiadających obecnie wyłącznie statyczny podgląd `PicturePreviewDemo` (Amstrad CPC Gate Array, MSX TMS9918A).

## Stan

plan. Aktualizacja: 2026-12-10.

## Zadania

### 1. Commodore VIC-20 i Plus/4

- [x] **C3.1 Utworzyć `Vic6560Demo.cs` (`Id = "vic20.vic6560"`, `Chip = "VIC 6560/6561"`, `Group = "Commodore"`):**
  - `DemoCapabilities.Frame | Audio | Waveform | Registers | Events`.
  - Grafika: tryb znakowy 22×23 (PAL/NTSC), znaki o podwójnej wysokości (8×16), tryb multicolor i ramka/tło (`$900F`).
  - Dźwięk: 3 głosy prostokątne (bas, alt, sopran) + kanał szumu (`$900A..$900E`) i regulacja głośności.
  - Dodać tryby VIC-20 do `PictureModeCatalog` (hires 176×184, multicolor 88×184). Zrobione jako 176×176 i 88×176: kod znaku ma 8 bitów, więc komórek jest najwyżej 256; 22×23 komórek 8×8 (506) się nie zmieści, 22×11 komórek 8×16 (242) tak.
- [x] **C3.2 Utworzyć `Ted7360Demo.cs` (`Id = "plus4.ted7360"`, `Chip = "TED 7360"`, `Group = "Commodore"`):**
  - `DemoCapabilities.Frame | Audio | Waveform | Registers | Events` (uzupełnienie istniejącego `TedPictureModes`).
  - Paleta 121 kolorów TED (15 barw × 8 luminancji + czerń), tryb tekstowy/ECM/bitmapowy, 2 kanały dźwięku (ton + szum na kanale 2), 3 timery 16-bitowe i przerwanie rastra.

### 2. ZX Spectrum i Sinclair QL

- [x] **C3.3 Utworzyć `ZxUlaDemo.cs` (`Id = "zx.ula"`, `Chip = "ULA"`, `Group = "Sinclair"`):**
  - `DemoCapabilities.Frame | Audio | Waveform | Registers | Events`.
  - Ekran 256×192 z atrybutami 8×8 (INK/PAPER/BRIGHT/FLASH co 16 ramek), kolor ramki (`FEh` bity 0–2) oraz głośniczek beepera (bit 4 portu `FEh`).
  - Dodać `ZxSpectrumPictureMode` do `PictureModeCatalog` (256×192, 2 kolory z 8 + BRIGHT na blok 8×8).
- [x] **C3.4 Utworzyć `ZxW5100Demo.cs` (`Id = "zx.w5100"`, `Chip = "W5100 (Spectranet)"`, `Group = "Sinclair"`):**
  - `DemoCapabilities.Registers | Events`: rejestry wspólne (`MR`, `IMR`, `GAR`, `SIPR`), konfiguracja gniazda 0 (status, port, bufory TX/RX) i test lokalnej pętli / ramki bez wychodzenia do sieci hosta.
- [x] **C3.5 Utworzyć `Zx8301VideoDemo.cs` (`Id = "ql.zx8301"`, `Chip = "ZX8301"`, `Group = "Sinclair QL"`):**
  - `DemoCapabilities.Frame | Registers | Events`: przełączanie trybu `Mode 4` (512×256, 4 kolory) i `Mode 8` (256×256, 8 kolorów + atrybut `FLASH`), wygaszanie ekranu (`MC_STAT`), oraz dodać `SinclairQlPictureModes` do `PictureModeCatalog`.
- [x] **C3.6 Utworzyć `Zx8302Demo.cs` (`Id = "ql.zx8302"`, `Chip = "ZX8302"`, `Group = "Sinclair QL"`):**
  - `DemoCapabilities.Registers | Events`: zegar RTC, kontrola przerwań (`PC_INTR`), kolejka komunikatów IPC i status napędów Microdrive.

### 3. Pełne dema interaktywne dla MSX TMS9918A i Amstrad CPC Gate Array

- [x] **C3.7 Utworzyć `Tms9918Demo.cs` (`Id = "msx.tms9918"`, `Chip = "TMS9918A"`, `Group = "MSX"`):**
  - `DemoCapabilities.Frame | Registers | Events`: wszystkie 4 tryby VDP (`Graphics I`, `Graphics II`, `Multicolor`, `Text 40×24`), 32 sprzętowe sprite'y (8×8 / 16×16 / powiększenie `MAG`), limit 4 sprite'ów na linię (flaga `5S` i numer w rejestrze statusu) oraz kolizja sprite'ów (`C` w rejestrze statusu).
- [x] **C3.8 Utworzyć `CpcGateArrayDemo.cs` (`Id = "cpc.gatearray"`, `Chip = "Gate Array"`, `Group = "Amstrad CPC"`):**
  - `DemoCapabilities.Frame | Registers | Events`: przełączanie trybów 0/1/2 (160×200 16 kol., 320×200 4 kol., 640×200 2 kol.), 27-kolorowa paleta sprzętowa z podziałem rastra (`HSYNC` counter -> przerwanie co 52 linie) i sterowanie pamięcią ROM/RAM.

### 4. Kaypro i SuperPET

- [x] **C3.9 Utworzyć `Z80PioSioDemo.cs` (`Id = "kaypro.z80piosio"`, `Chip = "Z80 PIO / SIO"`, `Group = "Kaypro"`):**
  - Tryby PIO (0–3: wyjście, wejście, dwukierunkowy, bitowy z maską przerwań) oraz kanały SIO A/B (nadawanie/odbiór asynchroniczny, wektor przerwania i status `RR0..RR2`).
- [x] **C3.10 Utworzyć `SuperPet6702Demo.cs` (`Id = "pet.dongle6702"`, `Chip = "Klucz 6702"`, `Group = "Commodore"`):**
  - `DemoCapabilities.Registers | Events`: sekwencja zapisów i odczytów układu zabezpieczającego `6702` weryfikująca deterministyczną odpowiedź sprzętową.

### 5. Weryfikacja etapu

- [x] **C3.11 Dodać testy jednostkowe w `WpfApp4.Emu.ChipDemos.Tests`, sprawdzić `PicturePreviewDemoTests` i zaktualizować [chip-inventory.md](../../chips/inventory.md).**

## Powiązane materiały

- [Spis treści planu](README.md)
- [Spis układów](../../chips/inventory.md)
