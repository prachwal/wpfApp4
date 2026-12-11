# Dema i testery układów: plan prac

> **Dla wykonawcy:** przeczytaj ten plik oraz dokument danego etapu. Wykonuj jedno zadanie naraz i odhaczaj pola `- [ ]` po spełnieniu wszystkich kryteriów (kod, testy, weryfikacja w `ChipDemos` i aktualizacja [chip-inventory.md](../../chips/inventory.md)).

## Cel i zakres

Zaprojektowanie oraz wdrożenie kompletnego zestawu demonstracji i testerów w [WpfApp4.Emu.ChipDemos](../../../../src/Emulation/WpfApp4.Emu.ChipDemos/WpfApp4.Emu.ChipDemos.csproj) dla:
- brakujących układów z [chip-inventory.md](../../chips/inventory.md) (oznaczonych obecnie jako `brak`),
- przebudowy istniejących dem podstawowych lub zaślepek (`AtariChipDemo`, dema oparte wyłącznie o `RegisterTesterDemo` albo `PicturePreviewDemo`) do pełnej formy pokrywającej kluczowe obszary sprzętowe.

**Poza zakresem:** duplikowanie kodu układów (każde demo używa rzeczywistej klasy z `src/Emulation`), zmiana zachowania maszyn poza wydzieleniem lub udostępnieniem istniejących metod diagnostycznych.

## Stan

plan. Aktualizacja: 2026-12-10.

## Spis treści

| Plik | Zakres | Układy i obszary |
|---|---|---|
| [00-architektura-i-przebudowa.md](00-architektura-i-przebudowa.md) | Standard dema i przebudowa istniejących | Kontrakt jakości `ChipDemo`, przebudowa `AtariChipDemo`, `SidVoicesDemo`, `SidAdvancedDemos`, `AyDemos`, `VicIIDemos`, `Cia6526Demos`, `Via6522TimersDemo`, `Pia6820ControlLinesDemo`, `Ppi8255PortsDemo` |
| [01-uklady-wspolne-i-szeregowe.md](01-uklady-wspolne-i-szeregowe.md) | Brakujące układy wspólne i szeregowe | `Wd1793`, `AmigaPaulaSerial`, `Mos6551` (ACIA), `SerialLineUart` |
| [02-amiga-i-atari-68000.md](02-amiga-i-atari-68000.md) | Brakujące układy 16/32-bit (68000) | Amiga (`AmigaCopper`, `AmigaBlitter`, `AmigaCia8520`), Atari ST (`AtariStShifter`, `Mfp68901`, `Mc6850Acia`), Mega Drive (`MegaDriveVdp`, `Ym2612`, `Sn76489Psg`), Apple Lisa (`LisaMmu`) |
| [03-8bit-wideo-i-dzwiek.md](03-8bit-wideo-i-dzwiek.md) | Brakujące układy 8-bit i ich tryby | VIC-20 (`Vic6560`), Plus/4 (`Ted7360`), ZX Spectrum (`ZxUla`, `ZxW5100`), Sinclair QL (`Zx8301Video`, `Zx8302Peripheral`), CPC (`CpcGateArray`), MSX (`Tms9918a`), Kaypro (`Z80Pio`, `Z80Sio`), SuperPET (`SuperPetDongle6702`) |
| [04-rodzina-pc-i-siec.md](04-rodzina-pc-i-siec.md) | Brakujące układy PC / sieć i przebudowa PC | `Wd1003Controller`, `XtIdeController`, `Ne2000`, `AtDmaController`, `CascadedPic8259`; przebudowa `SoundBlasterDemo`, `AdLibOpl2Demo`, `Crtc6545Demo`, `Fdc765Demo`, `Uart8250Demo`, `Pit8253ModesDemo` |

## Standard docelowy każdego dema

1. **Rzeczywisty układ:** demo używa klasy z `src/Emulation/*`, bez własnej reimplementacji logiki układu.
2. **Interaktywność:** sensowne parametry (`DemoParameter`: tryb, kanał, dzielnik, filtr, scenariusz `ChipScenario`) zmieniające zachowanie na żywo w `OnParameterChanged` / `OnStep`.
3. **Obserwowalność:**
   - układy graficzne: `DemoCapabilities.Frame` + właściwe `PixelAspect` (4:3) i `Resolution`, a dla układów bitmapowych/kafelkowych także tryby w `PictureModeCatalog`;
   - układy dźwiękowe: `DemoCapabilities.Audio | DemoCapabilities.Waveform` (44 100 Hz, bez alokacji w pętli próbek);
   - rejestry i zdarzenia: `ReadRegisters()` i `Record(...)` dla kluczowych przejść stanu (IRQ, DMA, przepełnienia, kolizje).
4. **Automatyczne testy (`RunChecks`):** co najmniej 4–6 asercji sprawdzających kluczowe cechy sprzętowe (timery, przerwania, DMA, tryby wideo/audio, błędy graniczne).
5. **Testy jednostkowe i MCP:** testy w `WpfApp4.Emu.ChipDemos.Tests`, kontrola przez MCP `chip_demos` (`list`, `run`, `status`, `result`, `set_param`) oraz aktualizacja kolumny `Dema / testy` w [chip-inventory.md](../../chips/inventory.md).

## Weryfikacja

```powershell
dotnet build WpfApp4.slnx --nologo -v minimal
dotnet test tests/Emulation/WpfApp4.Emu.ChipDemos.Tests --no-build --nologo -v minimal
dotnet test tests/Modules/WpfApp4.Modules.ChipDemos.Tests --no-build --nologo -v minimal
pwsh -NoProfile -File scripts/validate-docs.ps1
```

## Powiązane materiały

- [Spis układów](../../chips/inventory.md)
- [Dokumentacja importu ChipDemos](../../../import/t13-chipdemos.md)
- [Standard dokumentacji](../../../documentation-standard.md)
