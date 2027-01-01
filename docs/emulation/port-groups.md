# Grupy portów sprzętowych dla 45 maszyn (Epic #73)

Zamiast 45 osobnych implementacji panelu tylnego (`RearPanel`) i adapterów portów, wszystkie maszyny są przypisane do **6 grup współdzielonych** w `MachinePortGroupCatalog` (`src/WpfApp4.Abstractions/Services/EmulatorPortsContracts.cs`).

## Grupy implementacyjne

| Grupa | Zakres wspólny | Maszyny |
|---|---|---|
| `CommodoreBus` | IEC (1541/1571), IEEE-488, User Port, kartridż/REU | `c64`, `c128`, `vic20`, `plus4`, `pet` (5) |
| `ExpansionStorage` | Sloty ekspansji (ISA, Zorro, sloty Apple II), dyski SCSI/SASI/ProFile/DF/FDC, kartridże, Microdrive | `pc`, `amiga`, `atarist`, `macintosh`, `applelisa`, `x68000`, `apple2`, `apple2e`, `amstrad`, `msx`, `msx2`, `zxspectrum`, `zx80`, `zx81`, `sinclairql`, `atari800`, `bbcmicro`, `atom`, `oric`, `coco`, `einstein`, `sordm5`, `mtx`, `svi`, `kaypro`, `trs80`, `cpm`, konsole (9) |
| `SerialParallel` | RS-232 (`SerialPortViewModel`), Centronics / drukarki (`PrinterPanelViewModel`), SIO, MIDI | `pc`, `amiga`, `atarist`, `macintosh`, `applelisa`, `x68000`, `c64`, `c128`, `vic20`, `plus4`, `amstrad`, `msx`, `msx2`, `zxspectrum`, `zx81`, `sinclairql`, `atari800`, `bbcmicro`, `atom`, `oric`, `coco`, `einstein`, `sordm5`, `mtx`, `svi`, `kaypro`, `trs80` |
| `GameControllers` | Porty joysticków DE-9, mysz, gamepady, keypady, Link Cable | `nes`, `gameboy`, `megadrive`, `mastersystem`, `sg1000`, `colecovision`, `atari5200`, `cosmacvip`, `creativision`, `c64`, `c128`, `vic20`, `plus4`, `pc`, `amiga`, `atarist`, `x68000`, `apple2`, `apple2e`, `amstrad`, `msx`, `msx2`, `zxspectrum`, `atari800`, `bbcmicro`, `coco`, `sordm5`, `mtx`, `svi` |
| `TerminalAscii` | Szeregowe / równoległe terminale znakowe ASCII | `cpm`, `apple1`, `console6502`, `console68000`, `console1802` (5) |
| `CoreAv` | Wyjście wideo (RF/RGB/Composite/VGA) i audio | Wszystkie komputery i konsole (41) |

## Wzorzec referencyjny
- `WpfApp4.Modules.Amiga` (`AmigaViewModel`) implementuje `IEmulatorPortsController` z zachowaniem dotychczasowych właściwości `RearPanelPorts` / `ExpansionSlots`.
- Wspólny kontrakt: [EmulatorPortsContracts.cs](../../src/WpfApp4.Abstractions/Services/EmulatorPortsContracts.cs).
