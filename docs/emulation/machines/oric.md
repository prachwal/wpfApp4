# Tangerine Oric-1 / Oric Atmos (`oric`)

Tangerine Oric-1 (1983) and Oric Atmos (1984) are 8-bit home computers designed by Tangerine Computer Systems, based on the MOS Technology 6502A running at 1.0 MHz with a custom ULA, 6522 VIA, and AY-3-8912 programmable sound generator.

## Specifications
- **CPU**: MOS 6502 @ 1.0 MHz (`WpfApp4.Emu.Cpu.Mos6502`)
- **Video**: `OricUla` (240×224 ARGB, 40×28 text mode at `0xBB80` and 240×200 hires mode at `0xA000–0xBF3F` with 3 bottom text rows and serial attributes for ink, paper, blink, double-height, and alternate charset)
- **Audio**: `Ay38910` (AY-3-8912 compatible @ 1.0 MHz, 44.1 kHz PCM) driven via VIA 6522 Port A + CA2 (`BC1`) / CB2 (`BDIR`)
- **Memory**: 48 KB RAM + 16 KB Microdisc overlay RAM (`oric-atmos`) or 16 KB mirrored RAM (`oric-1`), 16 KB system ROM (`0xC000–0xFFFF`)
- **I/O (`0x0300–0x03FF`)**: VIA 6522 (`0x0300–0x030F`), Microdisc WD1793 FDC + ROM/EPROM paging (`0x0310–0x031F`)
- **Media**: Cassette images (`.tap`), Microdisc floppy disks (`.dsk`), custom ROM / EPROM images (`.rom`)

## Implementation in WpfApp4
- Emulation library: `WpfApp4.Emu.Machines.Oric`
- WPF module: `WpfApp4.Modules.Oric` (Module ID `"oric"`, Order 83)
- Profiles: `oric-atmos` (48 KB RAM) and `oric-1` (16 KB RAM)

## Peryferia i ograniczenia

- Kaseta `.tap` podaje impulsy na VIA CB1 podczas pracy silnika PB6. Ramki zawierają synchronizację, osiem bitów danych, parzystość i bity stopu. Stan zawiera dane taśmy i pozycję impulsu.
- Drukarka Centronics korzysta z VIA PA0–PA7, aktywnego niskim poziomem strobe PB4 i potwierdzenia CA1. Wyjście obsługuje wspólny model drukarki.
- Opcjonalny interfejs 6551 zajmuje `$031C–$031F` i zgłasza IRQ do CPU. Jest dostępny w katalogu rozszerzeń. Nie emuluje wszystkich historycznych kart szeregowych.
- Microdisc korzysta z WD1793. Weryfikacja startu DOS wymaga lokalnego ROM-u i obrazu dysku. MCP potwierdził wydruk i transmisję 6551 w obu kierunkach z ROM-em diagnostycznym.
- Opcjonalny Jasmin mapuje WD1793 pod `$03F4–$03F7` i udostępnia cztery napędy. Włączenie wymaga lokalnego `roms/oric/jasmin.rom` o rozmiarze 2048 bajtów. Rozruch DOS pozostaje do sprawdzenia z właściwym ROM-em.
- Nagrania kasety można zapisać jako WAV i ponownie odtworzyć w emulatorze.

MCP udostępnia nośniki przez `emulator_media`, rozszerzenie przez `set_expansion`, druk przez `printer_raw`/`printer_save`/`printer_clear`, a port szeregowy przez `serial_*`.

Źródła sprzętowe — [Getting More From Your Oric](https://www.defence-force.org/computing/oric/library/lib_coding_basic/files/getting_more_from_your_oric.pdf) oraz [mapowanie ACIA w Phosphoric](https://github.com/benedictemarty/Phosphoric/blob/main/README.md).
