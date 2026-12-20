# Peripherals & Ports Implementation Plan for New 8-Bit Machines

**Status:** Draft (Implementation Spec)  
**Scope:** `svi`, `atom`, `creativision`, `sordm5`, `einstein`, `mtx`, `bbcmicro`, `oric`, `coco`  
**Goal:** Bring all 9 machines to complete, testable parity for tape/cassette, floppy disk drives, Centronics printers, and serial (RS-232 / RS-423) ports using existing `WpfApp4` device/abstraction libraries and MCP contracts.

---

## 1. Shared Building Blocks Already in Repository

Reuse existing shared components rather than reimplementing protocols per machine:

- **Printers (`Centronics`)**: `WpfApp4.Emu.Devices.Printers` (`CentronicsPrinterPort`, `PrinterProfiles`, `IEmulatorPrinterController`)
- **Serial (`RS-232` / `RS-423`)**: `WpfApp4.Modules.SerialDevices` (`ISerialPeripheralFactory`, `IEmulatorSerialController`, `SerialLineOptions`)
- **Floppy (`WD1793` / `WD1770`)**: `WpfApp4.Emu.Devices.WesternDigital` (`Wd1793`) + `WpfApp4.Emu.Devices.Floppy` (`FloppyDiskImage`, `DskImageParser`, `DskImage`)
- **UI & Media**: `WpfApp4.Abstractions/Controls/DriveTile.xaml`, `MediaLocks`, `IEmulatorDiskController`, `IEmulatorTapeController`, `IEmulatorExpansionController`
- **MCP**: All new media/ports must be wired through `EmulatorExtensionContracts.cs` so `emulator_control` and `emulator_media` work automatically.

---

## 2. Priority Order & Work Packages

### Package A — Cassette / Tape Support (High Impact for TOSEC & Software Loading)

| Machine | Format(s) | Hardware Interface | Emulation & Session Changes |
| :--- | :--- | :--- | :--- |
| **CoCo / Dragon 32** (`coco`) | `.cas`, `.wav` | `Pia2` PB0 (cassette in), DAC out, CB2 motor (`CassetteMotorOn`) | Add `CoCoCassetteDeck` (`.cas` FSK 1200/2400 Hz bit-stream into `Pia2.PortBInput` bit 0 when motor on). Wire `IEmulatorTapeController` on `CoCoViewModel` + `DriveTile Face="Cassette"` in `CoCoTemplates.xaml`. |
| **Spectravideo SVI** (`svi`) | `.cas` | `Ppi8255` / PSG port A bit 7 (cassette read) + motor relay | Add `SviCassetteDeck` (`.cas` sync header `0x55...0x7F` + byte/bit stream). Wire `IEmulatorTapeController` + `DriveTile Face="Cassette"`. |
| **Acorn Atom** (`atom`) | `.uef`, `.tap`, `.wav` | `Ppi8255` PC4/PC5 (CUTS 300/1200 baud) + `Via6522` | Add `AtomCassetteDeck` (300/1200 baud Kansas City tone/pulse stream). Wire `IEmulatorTapeController` + `DriveTile Face="Cassette"`. |
| **Sord M5** (`sordm5`) | `.cas` | `Z80Pio` / port `0x40` EAR/MIC + motor | Add `SordM5CassetteDeck` (2000 baud pulse stream). Wire `IEmulatorTapeController` + `DriveTile Face="Cassette"`. |
| **Memotech MTX** (`mtx`) | `.mtx`, `.wav` | `Z80Ctc` + cassette ear/mic port (`0x03`/`0x1F`) | Add `MtxCassetteDeck` (2400 baud pulse stream). Wire `IEmulatorTapeController` + `DriveTile Face="Cassette"`. |
| **BBC Micro** (`bbcmicro`) | `.uef` | `6850 ACIA` (`0xFE08..0xFE09`) + `Serial ULA` (`0xFE10`) | Add `Acia6850` + `UefTapeDeck` (1200 baud chunks `0x0100`/`0x0110`/`0x0112`). Wire `IEmulatorTapeController` + `DriveTile Face="Cassette"`. |

---

### Package B — Floppy Disk Controllers & UI Separation

| Machine | Format(s) | Controller & ROM | Emulation & UI Changes |
| :--- | :--- | :--- | :--- |
| **Tatung Einstein** (`einstein`) | `.dsk` (CPC Extended DSK) | `Wd1793` (already wired) | Move `.dsk` out of `Cartridge` slot into dedicated `Floppy` slot(s) (`IEmulatorDiskController` for Drive 0/1) with `DriveTile Face="Floppy"` in `EinsteinTemplates.xaml`. |
| **CoCo / Dragon 32** (`coco`) | `.dsk`, `.vdk` | `Wd1793` / `Wd2797` at `$FF40-$FF43` + drive/side latch `$FF40` + Disk BASIC ROM (`disk11.rom` / `ddos10.rom` at `$C000-$DFFF`) | Add optional `coco-fdc` / `dragon-dos` expansion (`IEmulatorExpansionController`), `Wd1793` on `CoCoBus`, `IEmulatorDiskController` (2 drives), and `DriveTile Face="Floppy"` in `CoCoTemplates.xaml`. |
| **Spectravideo SVI** (`svi`) | `.dsk` | `Wd1793` (SVI-605 Super Expander ports `0x30-0x38`) | Add `svi-fdc` expansion (`IEmulatorExpansionController`), `Wd1793` + `IEmulatorDiskController` (2 drives). |
| **Memotech MTX** (`mtx`) | `.dsk` | `Wd1793` (FDX/SDX ports `0x10-0x14`) | Add `mtx-fdc` expansion, `Wd1793` + `IEmulatorDiskController`. |
| **Acorn Atom** (`atom`) | `.dsk`, `.ssd` | `i8271` FDC (`0x0A00-0x0A03`) + Atom DOS ROM (`0xE000-0xEFFF`) | Add `atom-dos` expansion + `I8271Fdc` (shared with BBC Micro 8271 if needed) + `IEmulatorDiskController`. |

---

### Package C — Centronics Printer Ports

All machines below have parallel latch/strobe lines suitable for `CentronicsPrinterPort` + `IEmulatorPrinterController` (`printer_raw`, `printer_save`, `printer_clear`):

1. **Oric-1 / Atmos** (`oric`): `Via6522` Port A (`PB4` strobe, `CA1` ACK) → wire `CentronicsPrinterPort` directly in `OricBus`.
2. **BBC Micro** (`bbcmicro`): `Via6522` (System/User VIA printer port `PB` + `CA2`/`CA1`) → wire `CentronicsPrinterPort` in `BbcMicroBus`.
3. **Acorn Atom** (`atom`): `Ppi8255` Port C/A Centronics → wire `CentronicsPrinterPort` in `AtomBus`.
4. **Dragon 32** (`coco` when `IsDragon32`): `Pia2` Port B / `Pia1` printer strobe (`$FF02`/`$FF20`) → wire `CentronicsPrinterPort` for `Dragon32Profile`.
5. **Tatung Einstein** (`einstein`): `Z80Pio` Port A/B Centronics (`0x10-0x13`) → wire `CentronicsPrinterPort` in `EinsteinBus`.
6. **SVI / Sord M5 / MTX**: Centronics I/O ports (`0x90-0x91` SVI, `0x40` Sord M5, `0x00/0x04` MTX) → wire `CentronicsPrinterPort`.

---

### Package D — Serial Ports (`RS-232` / `RS-423`)

Wire `IEmulatorSerialController` + `ISerialPeripheralFactory` (`terminal`, `loopback`, `bbs`, `modem`, `modem-tcp`, `file`):

1. **BBC Micro** (`bbcmicro`): `6850 ACIA` (`0xFE08..0xFE09`) + `Serial ULA` (`0xFE10`, RS-423 mode).
2. **Tatung Einstein** (`einstein`): `Z80 SIO` / `8251 USART` (`0x10-0x11` / `0x14-0x15` depending on Tatung port map).
3. **CoCo / Dragon 32** (`coco`): Bit-banged `RS-232` on `Pia2` (`PB0` TX, `PB2` RX) at 300–2400 baud.
4. **SVI / MTX / Oric**: Expansion serial (`8250`/`8251`/`6551 ACIA`) gated behind `IEmulatorExpansionController`.

---

## 3. Verification Checklist (Per Machine After Implementation)

1. **Unit tests**:
   - `dotnet test tests/Emulation/WpfApp4.Emu.Machines.<Machine>.Tests/... --no-restore --nologo -v minimal -m:1 -nr:false`
   - `dotnet test tests/Modules/WpfApp4.Modules.<Machine>.Tests/... --no-restore --nologo -v minimal -m:1 -nr:false`
2. **Runtime MCP verification (`WpfApp4.exe`)**:
   - `machines_control` `add` + `open`
   - `emulator_media` (`tape_insert` / `disk_insert`) + BASIC load command (`CLOAD` / `RUN"..."` / `DIR`)
   - `emulator_control` `printer_raw` (for Centronics) and `serial_attach` `loopback` (for RS-232)
   - `window_control` `screenshot` to verify `DriveTile` / side-panel UI layout (no clipped labels or collapsed panels).
