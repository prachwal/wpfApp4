# Commodore 128 — 4 stacje dysków (`#8–#11`), drukarka IEC i User Port

Dokument opisuje architekturę rozszerzeń peryferyjnych **Commodore 128** (`WpfApp4.Emu.Machines.C128` + `WpfApp4.Modules.C128`), wykorzystującą współdzielone komponenty z rodziny Commodore / C64.

## 1. Model 4 stacji dysków mieszanych typów (`#8–#11`)

Szyna szeregowa **`CbmIecBus`** działa w modelu *wired-AND* i natywnie obsługuje wiele urządzeń jednocześnie (zarówno urządzenia HLE, jak i punkty końcowe linii `CbmIecLineEndpoint`).

### Typy stacji (`C128DriveType`)
| Typ | Opis | Adres IEC | Wymagany ROM | Formaty nośników |
|---|---|---|---|---|
| `None` | Slot pusty / odłączony | — | brak | — |
| `Hle1541` | Emulacja wysokopoziomowa (`C64DiskDrive`) | `8–11` | brak | `.d64`, `.prg` |
| `Physical1571` | Pełna emulacja stacji 1571 (`C128PhysicalDrive`) z Fast/Burst IEC | `8–11` (VIA1 PB5/PB6) | `c128/1571.rom` (32 KB) | `.d64`, `.d71`, `.prg` |
| `Physical1541` | Pełna emulacja stacji 1541 (`Cbm1541DriveMachine`) | `8–11` (VIA1 PB5/PB6) | `1541.rom` (16 KB) | `.d64`, `.g64`, `.prg` |

### Organizacja slotów (`C128DriveSlot`)
- `C128Machine.Drives` zawiera **4 niezależne sloty** o stałych numerach urządzeń IEC: `8, 9, 10, 11`.
- Domyślna konfiguracja zachowuje pełną kompatybilność wsteczną:
  - slot `0` (`#8`): `Physical1571` (jeśli dostępny jest `1571.rom`) albo `Hle1541`,
  - sloty `1–3` (`#9–#11`): `None` (aktywowane przez `ConfigureDrive(slotIndex, type, rom)`).
- Właściwości `C128Machine.Disk` oraz `C128Machine.PhysicalDrive` wskazują na slot `0` (`#8`).
- `MediaLocks` blokuje obrazy osobno dla każdego slotu (`disk8`, `disk9`, `disk10`, `disk11`).
- W `TickDevices()` odświeżane są wyłącznie aktywne stacje fizyczne bez dodatkowych alokacji na cykl.
- Gdy wszystkie stacje fizyczne zostaną odłączone, `CbmIecBus` wraca automatycznie do trybu wirtualnego (HLE).

## 2. Drukarka IEC (`#4 / #5`)

- `C128Machine` udostępnia właściwość `Iec` oraz metodę `AttachPrinter(ICbmIecDevice? printer)`.
- `C128EmulatorSession` używa współdzielonego `PrinterHost(PrinterTransport.Iec, ...)` i podpina wybraną drukarkę (np. MPS-801 / FX-80 / NL-10) bezpośrednio do tej samej szyny `CbmIecBus`, co stacje dysków.
- `C128ViewModel` implementuje `IEmulatorPrinterController`, `IEmulatorPrinterNotifications` oraz `IPrinterExpansionHost`.

## 3. User Port (RS-232 / CIA-2)

- `C128Machine` instancjonuje współdzielony `C64CycleUserPortAdapter` (`UserPort`) oraz `C64UserPortSerial` (`SerialPort`, `up9600: false`, taktowanie `ClockHz`), podłączone do `_cia1` i `_cia2`.
- Linie IEC na `CIA-2 Port A` (`ClockReleased` / `DataReleased`) pozostają odseparowane od linii `PA2` / `Port B` / `FLAG2` User Portu.
- `C128EmulatorSession` i `C128ViewModel` wystawiają `IEmulatorSerialHost` / `SerialHostEndpoint`.
