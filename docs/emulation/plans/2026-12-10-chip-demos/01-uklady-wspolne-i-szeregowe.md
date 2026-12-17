# Etap 1: Brakujące układy wspólne i szeregowe

## Cel i zakres

Dodanie dem i testerów dla brakujących układów wspólnych (kontroler dyskietek `Wd1793` oraz porty szeregowe `AmigaPaulaSerial`, `Mos6551`, `SerialLineUart`) zgodnie z [chip-inventory.md](../../chips/inventory.md).

## Stan

plan. Aktualizacja: 2026-12-10.

## Zadania

### 1. WD1793 / WD177x ([Wd1793.cs](../../../../src/Emulation/WpfApp4.Emu.Devices.WesternDigital/Fdc/Wd1793.cs))

- [x] **C1.1 Utworzyć `Wd1793Demo.cs` (`Id = "wd1793"`, `Group = "Wieloplatformowe"`):**
  - `DemoCapabilities.Registers | Events` ze scenariuszami: `seek-restore`, `read-sector`, `write-sector`, `force-interrupt`.
  - Podłączyć wirtualny obraz ścieżki w pamięci, komendy Type I (`Restore`, `Seek`, `Step In/Out`, weryfikacja ścieżki `TR00`), Type II (`Read Sector`, `Write Sector` z bajtami `DRQ` i `INTRQ`) oraz Type IV (`Force Interrupt`).
  - `ReadRegisters`: `STATUS`, `TRACK`, `SECTOR`, `DATA`.
  - `RunChecks`: sprawdzenie bitu `TR00` po `Restore`, zgodności `TRACK` po `Seek`, odczytu i zapisu sektora z weryfikacją sumy kontrolnej/danych, flagi `BUSY`/`DRQ`/`INTRQ` oraz obsługi `Record Not Found` dla nieistniejącego sektora.
- [x] **C1.2 Dodać testy `Wd1793DemoTests.cs` i wpisać do `ChipDemoCatalog`.**

### 2. Paula UART ([AmigaPaulaSerial.cs](../../../../src/Emulation/WpfApp4.Emu.Machines.Amiga/AmigaPaulaSerial.cs))

- [x] **C1.3 Utworzyć `AmigaPaulaSerialDemo.cs` (`Id = "amiga.paula.serial"`, `Chip = "Paula UART"`, `Group = "Amiga"`):**
  - `DemoCapabilities.Registers | Events | Text` z parametrami: `baud` (`SERPER`), `mode9bit` (Toggle 8/9 bitów), `loopback` (`WirePlug` Toggle), `break` (`ADKCON` `UARTBRK`).
  - Prezentacja nadawania (`SERDAT`) i odbioru (`SERDATR`), przejścia `TBE` / `TSRE` / `RBF`, błędu przepełnienia (`OVRUN`) oraz linii modemowych (`DTR`/`RTS`/`CTS`/`DSR`/`DCD`).
  - `RunChecks`: pętla zwrotna 8-bitowa, ramka 9-bitowa (zarówno bit 8 = 0 jak i 1), wykrywanie `OVRUN` i czyszczenie przez potwierdzenie `RBF`, czas znaku zgodny z `SERPER`, stan `TransmitLineLow` przy `UARTBRK`.
- [x] **C1.4 Dodać testy `AmigaPaulaSerialDemoTests.cs` i wpisać do `ChipDemoCatalog`.**

### 3. ACIA 6551 ([Mos6551.cs](../../../../src/Emulation/WpfApp4.Emu.Devices.MosTechnology/Mos6551.cs)) i SerialLineUart ([SerialLineUart.cs](../../../../src/Emulation/WpfApp4.Emu.Abstractions/Serial/SerialLineUart.cs))

- [x] **C1.5 Utworzyć `Acia6551Demo.cs` (`Id = "mos6551"`, `Chip = "ACIA 6551"`, `Group = "Commodore"`):**
  - `DemoCapabilities.Registers | Events | Text` z parametrami: prędkość z `CONTROL`, parzystość z `COMMAND`, tryb echo/loopback.
  - Weryfikacja w `RunChecks`: rejestr `STATUS` (`TDRE`, `RDRF`, `IRQ`, `OVRN`), odczyt/zapis `DATA`, programowy reset i przerwania RX/TX.
- [x] **C1.6 Utworzyć `SerialLineUartDemo.cs` (`Id = "serial.uart"`, `Chip = "SerialLineUart"`, `Group = "Wieloplatformowe"`):**
  - Test pary nadajnik–odbiornik przez wspólny kabel szeregowy (`SerialByte`, kontrola przepływu `RTS/CTS`, opóźnienie transmisji według `SerialLineSettings`).
- [x] **C1.7 Dodać testy jednostkowe dla obu dem i zaktualizować [chip-inventory.md](../../chips/inventory.md).**

## Powiązane materiały

- [Spis treści planu](README.md)
- [Spis układów](../../chips/inventory.md)
