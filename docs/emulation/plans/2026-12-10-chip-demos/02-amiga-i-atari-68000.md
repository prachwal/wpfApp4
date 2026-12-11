# Etap 2: Brakujące układy Amigi i maszyn 68000

## Cel i zakres

Dodanie dem i testerów dla brakujących układów Amigi 500 (Copper, Blitter, CIA 8520) oraz pozostałych maszyn z procesorem 68000 (Atari ST, Sega Mega Drive, Apple Lisa).

## Stan

plan. Aktualizacja: 2026-12-10.

## Zadania

### 1. Amiga 500: Copper, Blitter, CIA 8520

- [x] **C2.1 Utworzyć `AmigaAgnusDemo.cs` (`Id = "amiga.agnus"`, `Chip = "Copper / Blitter"`, `Group = "Amiga"`):**
  - Połączyć `AmigaCopper`, `AmigaBlitter` i `AmigaDenise` na wspólnym Chip RAM (z osobnymi scenariuszami: `copper-raster`, `blitter-copy`, `blitter-line`, `blitter-fill`).
  - `DemoCapabilities.Frame | Registers | Events`:
    - **Copper**: lista `MOVE` zmieniająca `COLOR00` w kolejnych liniach rastra (`WAIT` na linię Y, `SKIP`, `COPJMP1`), widoczna na ramce `AmigaDenise`.
    - **Blitter**: kopiowanie prostokąta z przesunięciem i maskami (`BLTAFWM`/`BLTALWM`), operacje logiczne (`minterm`), wypełnianie obszarów oraz rysowanie linii we wszystkich 8 oktantach, flagi `BBUSY`/`BZERO` i przerwanie `BLIT`.
  - `RunChecks`: zmiana palety przez Coppera w dokładnej linii, poprawność mintermu i przesunięcia Blittera, flaga `BZERO` dla pustego wyniku, rysowanie linii w 8 oktantach, oczekiwanie Coppera na Blitter.
- [x] **C2.2 Utworzyć `AmigaCia8520Demo.cs` (`Id = "amiga.cia8520"`, `Chip = "CIA 8520"`, `Group = "Amiga"`):**
  - Scenariusze dla `AmigaCia8520`: nakładka ROM (`OVL` na PA0), wyjścia sterowania napędem na `CIA-B PB`, impuls indeksu na `FLAG`, zegar TOD (24-bitowy licznik ramkowy w 8520 zamiast BCD z 6526) oraz handshake portu szeregowego klawiatury.
  - `RunChecks`: 24-bitowy licznik TOD (różnica względem BCD 6526), przerwanie `FLAG`, przełączanie `OVL` i timery A/B.

### 2. Atari ST: Shifter, MFP 68901, MC6850 ACIA

- [x] **C2.3 Utworzyć `AtariStShifterDemo.cs` (`Id = "atarist.shifter"`, `Chip = "Shifter"`, `Group = "Atari ST"`):**
  - `DemoCapabilities.Frame | Registers | Events`: prezentacja 3 trybów ST (`Low 320×200 / 16 kol.`, `Medium 640×200 / 4 kol.`, `High 640×400 / mono`) na klasie `AtariStShifter`, z paletą 9-bitową ST (`$FF8240..$FF825E`).
  - Dodać `AtariStPictureModes.cs` do `PictureModeCatalog` (Low 320×200, Medium 640×200, High 640×400) i zweryfikować w `PicturePreviewDemoTests`.
- [x] **C2.4 Utworzyć `Mfp68901Demo.cs` (`Id = "atarist.mfp68901"`, `Chip = "MFP 68901"`, `Group = "Atari ST / Wspólne"`):**
  - Pokrycie timerów A–D (`TADR..TDDR`, preskalery), przerwań `IERA`/`IERB`/`IPRA`/`IPRB`/`ISRA`/`ISRB`, wektora przerwania `VR` (tryb AEI/SEI) oraz wewnętrznego USART.
- [x] **C2.5 Utworzyć `Mc6850AciaDemo.cs` (`Id = "atarist.mc6850"`, `Chip = "MC6850 ACIA"`, `Group = "Atari ST"`):**
  - Master reset, dzielniki zegara (`/1`, `/16`, `/64`), ramki 7/8-bitowe z parzystością, flagi `RDRF`/`TDRE`/`OVRN`/`IRQ` w pętli zwrotnej.

### 3. Sega Mega Drive: VDP, YM2612, SN76489

- [x] **C2.6 Utworzyć `MegaDriveVdpDemo.cs` (`Id = "megadrive.vdp"`, `Chip = "VDP"`, `Group = "Mega Drive"`):**
  - `DemoCapabilities.Frame | Registers | Events`: płaszczyzny `Plane A` / `Plane B`, tabela wzorców w VRAM, 9-bitowa paleta CRAM (64 kolory w 4 paletach), sprite'y i przewijanie poziome/pionowe.
  - Opcjonalnie dodać tryb do `PictureModeCatalog` (320×224, 4 palety po 16 kolorów z 512).
- [x] **C2.7 Utworzyć `MegaDriveAudioDemo.cs` (`Id = "megadrive.audio"`, `Chip = "YM2612 + SN76489"`, `Group = "Mega Drive"`):**
  - `DemoCapabilities.Audio | Waveform | Registers | Events`:
    - Kanały FM YM2612 (algorytmy 0–7, operatory 4-op, stereofonia L/R i kanał 6 w trybie DAC).
    - Kanały PSG SN76489 (3 generatory prostokątne + kanał szumu okresowego/białego).
    - `RunChecks`: oddzielna weryfikacja sygnału YM2612 FM, YM2612 DAC oraz wszystkich 4 kanałów SN76489.

### 4. Apple Lisa: MMU

- [x] **C2.8 Utworzyć `LisaMmuDemo.cs` (`Id = "lisa.mmu"`, `Chip = "Lisa MMU"`, `Group = "Apple Lisa"`):**
  - `DemoCapabilities.Registers | Events`: mapowanie 128 segmentów pamięci (`SOR`/`SLR`), prawa dostępu (RAM/ROM/I/O/błąd szyny) i tłumaczenie adresów w kolejnych kontekstach MMU.

### 5. Weryfikacja etapu

- [x] **C2.9 Dodać testy jednostkowe wszystkich nowych dem 68000 w `WpfApp4.Emu.ChipDemos.Tests` i zaktualizować [chip-inventory.md](../../chips/inventory.md).**

## Powiązane materiały

- [Spis treści planu](README.md)
- [Spis układów](../../chips/inventory.md)
- [Stan układów Amigi](../../chips/amiga-500/README.md)
