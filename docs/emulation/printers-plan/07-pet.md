# 7. PET i SuperPET: drukarka na magistrali IEEE-488

Zależy od: [etap 0](00-fundament.md) (host sesji uogólniony na różne magistrale) i na końcu listy, bo wymaga uogólnienia kodu, który dziś zakłada magistralę IEC. Rozmiar: średni do dużego.

## Cel i zakres

`OPEN4,4 : PRINT#4,... : CLOSE4` i `LIST` na drukarkę w PET-ach (2001, 4032, 8032, 8096) i SuperPET mają dostarczać bajty na emulowaną drukarkę podłączoną do magistrali IEEE-488 jako urządzenie 4 (rodzina CBM 4022/4023/8023). Poza zakresem: dokładny model drukarek PET (używamy najbliższego profilu z biblioteki).

## Stan w kodzie

- PET ma własną magistralę: `Ieee/PetIeeeBus` z `AttachDevice(IIeeeDevice)`; `PetMachine.Create` buduje `new Ieee.PetIeeeBus()` i podłącza `PetIeeeDiskDrive(8)`. **W słowniku `devices` maszyny nie ma wpisu `ieee`** (są `bus`, `keyboard`, `cassette`, `cassette2`, `speaker`, `userport`, `pia1`, `pia2`, `via`, `floppy`), więc sesja nie ma jak dotrzeć do magistrali; trzeba dodać `["ieee"] = ieee` (i w `SuperPetMachine`).
- Interfejs urządzenia: `IIeeeDevice` (`PrimaryAddress`, `DataAvailable`, `Eoi`, `OpenName(kanał)`, `SelectChannel(kanał)`, `EndTransfer()`, `CloseFile(kanał)`, `ResetChannels()`, `Write(bajt)`, `TryRead(out bajt)`). Drukarka jest urządzeniem tylko do zapisu.
- Wspólna sesja Commodore (`CbmEmulatorSession`) ma dziś `SupportsIecPrinter`, który dla PET jest `false`, i podłącza drukarkę do `CbmIecBus` z klucza `iec`. PET używa tej samej sesji (`PetEmulatorSession : CbmEmulatorSession`) i modelu widoku (`PetViewModel : CbmViewModel`), a widok to wspólny `RasterMachineView` z `PetTemplates.xaml`.
- Lokalne ROM-y: `roms/pet/`, `roms/superpet/`. Testy: `tests/Modules/WpfApp4.Modules.Pet.Tests`, `tests/Emulation/WpfApp4.Emu.Machines.Pet.Tests`; istnieje test `ThePetHasNoPrinter`, który **trzeba świadomie zmienić** (jego założenie przestaje być prawdziwe).

## Sprzęt i protokół

| Fakt | Jak sprawdzić |
|---|---|
| PET rezerwuje urządzenia 0–3 dla swoich funkcji; pozostałe adresy IEEE-488 to 4–30. Drukarka 4022 ma domyślny adres pierwotny 4 i obsługuje zwykły wydruk na kanale wtórnym 0. | [instrukcja PET 2001-8](https://retro-bobbel.de/zimmers/cbm/manuals/pet/Pet_User_Manual_Model_2001-8.pdf#page=69), [instrukcja CBM 4022](https://www.manualslib.com/manual/3365821/Commodore-Cbm-Printer-4022.html) |
| PET BASIC wysyła przez IEEE-488 te same sekwencje LISTEN/SECOND/dane/UNLISTEN, które `PetIeeeBus` już obsługuje dla stacji | `PetIeeeBus` i testy stacji |
| Dodatkowe kanały wtórne drukarki PET mają funkcje specyficzne dla modelu; ich znaczenie nie jest wspólne z trybem biznesowym MPS-801 | tabela adresów wtórnych w [instrukcji PET](https://retro-bobbel.de/zimmers/cbm/manuals/pet/Pet_User_Manual_Model_2001-8.pdf#page=154); pierwsza wersja obsługuje tylko kanał 0 |
| MPS-801 i MPS-803 są przybliżonymi profilami renderowania rodziny drukarek PET, nie emulacją protokołu 4022/8023 | [instrukcja CBM 4022](https://www.manualslib.com/manual/3365821/Commodore-Cbm-Printer-4022.html) |

## Decyzje

| Decyzja | Rekomendacja |
|---|---|
| Profil | MPS-801 (4022) jako domyślny; MPS-803 jako drugi; opisać, że to przybliżenie |
| Opcjonalna czy zawsze | Opcjonalna (`printer-*`), jak na innych maszynach Commodore |
| Jak uogólnić sesję | `CbmEmulatorSession` przestaje wołać `CbmIecBus` wprost: abstrakcyjna operacja „podłącz/odłącz drukarkę do magistrali maszyny” (przez delegat lub małą abstrakcję) implementowana w sesjach VIC-20/Plus/4 (IEC) i PET (IEEE). Rozstrzygnąć w etapie 0 przy projektowaniu `PrinterHost` |
| Adapter | `PetIeeePrinter : IIeeeDevice` korzysta ze wspólnego `PrintCapture`; zbiera tekst tylko z domyślnego kanału wtórnego 0 |
| SuperPET | Ta sama drukarka na obu magistralach (6502 i 6809 ma ten sam sprzęt IEEE); sprawdzić `SuperPetMachine.Create` |

## Checklista

### A. Weryfikacja
- [x] Udokumentowano adres 4, sekwencje LISTEN/SECOND/dane/UNLISTEN i ograniczenia kanałów wtórnych na podstawie instrukcji PET oraz 4022; test magistrali potwierdza przekazanie danych do urządzenia 4.

### B. Testy (czerwone)
- [x] `PetIeeePrinter`: nazwa OPEN pomijana, kanał 0 przechwytywany, urządzenie tylko do zapisu; test magistrali obejmuje transfer.
- [x] `PetIeeeBus`: drukarka pod adresem 4 działa obok stacji 8; wszystkie 129 testów magistrali i urządzeń PET przechodzą.
- [x] Test ROM-u: BASIC drukuje `HI` (w tym CR) na PET 4032 i 8032; test SuperPET 6502 również przechodzi.
- [x] Zmieniony `ThePetHasNoPrinter` zastąpiony testami drukarki PET i wspólnej infrastruktury Commodore.

### C. Emulacja
- [x] `["ieee"] = ieee` w `devices` w `PetMachine` i `SuperPetMachine`.
- [x] `PetIeeePrinter` jest dołączana pod adresem 4; przechwytywany jest zwykły tekst kanału wtórnego 0.

### D. Sesja i widok
- [x] `CbmEmulatorSession` obsługuje transport IEC i IEEE-488; regresja testów VIC-20 i Plus/4 przechodzi, w tym przebudowa z podłączoną drukarką.
- [x] Wydruk pozostaje podłączony po zmianie profilu i resecie; sprawdzają to test ROM-u i test modelu widoku.
- [x] `PetViewModel` wystawia `Printout` i rozszerzenia `printer-*`; wspólny widok pokazuje `PrinterCard` z tytułem IEEE-488.
- [x] Testy modelu widoku przechodzą.

### E. MCP i dokumentacja
- [x] Opis `emulator_control`, testy MCP, `printers.md`, `machines-roadmap.md`, `platformSpecificTodo` i `validate` zaktualizowane.

### F. Test w aplikacji (MCP)
- [x] PET 4032 i SuperPET 6502: przez MCP podłączono `printer-mps801`, wysłano tekst przez `OPEN4,4`/`PRINT#4`/`CLOSE4`, potwierdzono po 3 bajty i zapisano PNG przez `printer_save`. Kopie usunięto, aplikację zamknięto, ustawienia przywrócono do kopii sprzed prób.

### G. Odbiór
- [x] Definicja ukończenia z [README](README.md); commit `feat(pet): put a printer on the IEEE-488 bus`.

## Ryzyka i ograniczenia do opisania

- Największe ryzyko to uogólnienie sesji wspólnej dla VIC-20 i Plus/4: każda zmiana tam może zepsuć działającą drukarkę IEC. Dlatego ten etap jest ostatni i ma mutacyjne testy ochronne.
- Zestawy znaków PET (dwa różne) mogą wymagać własnego filtra; w pierwszej wersji PETSCII jak w C64.
- Drukarki PET-ów (4022/8023) nie są dokładnie MPS-801/803; opisać jako przybliżenie.
