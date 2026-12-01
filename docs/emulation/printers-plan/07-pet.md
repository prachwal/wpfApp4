# 7. PET i SuperPET: drukarka na magistrali IEEE-488

Zależy od: [etap 0](00-fundament.md) (host sesji uogólniony na różne magistrale) i na końcu listy, bo wymaga uogólnienia kodu, który dziś zakłada magistralę IEC. Rozmiar: średni do dużego.

## Cel i zakres

`OPEN4,4 : PRINT#4,... : CLOSE4` i `LIST` na drukarkę w PET-ach (2001, 4032, 8032, 8096) i SuperPET mają dostarczać bajty na emulowaną drukarkę podłączoną do magistrali IEEE-488 jako urządzenie 4 (rodzina CBM 4022/4023/8023). Poza zakresem: dokładny model drukarek PET (używamy najbliższego profilu z biblioteki).

## Stan w kodzie

- PET ma własną magistralę: `Ieee/PetIeeeBus` z `AttachDevice(IIeeeDevice)`; `PetMachine.Create` buduje `new Ieee.PetIeeeBus()` i podłącza `PetIeeeDiskDrive(8)`. **W słowniku `devices` maszyny nie ma wpisu `ieee`** (są `bus`, `keyboard`, `cassette`, `cassette2`, `speaker`, `userport`, `pia1`, `pia2`, `via`, `floppy`), więc sesja nie ma jak dotrzeć do magistrali; trzeba dodać `["ieee"] = ieee` (i w `SuperPetMachine`).
- Interfejs urządzenia: `IIeeeDevice` (`PrimaryAddress`, `DataAvailable`, `Eoi`, `OpenName(kanał)`, `SelectChannel(kanał)`, `EndTransfer()`, `CloseFile(kanał)`, `ResetChannels()`, `Write(bajt)`, `TryRead(out bajt)`). Drukarka jest urządzeniem tylko do zapisu.
- Wspólna sesja Commodore (`CbmEmulatorSession`) ma dziś `SupportsIecPrinter`, który dla PET jest `false`, i podłącza drukarkę do `CbmIecBus` z klucza `iec`. PET używa tej samej sesji (`PetEmulatorSession : CbmEmulatorSession`) i modelu widoku (`PetViewModel : CbmViewModel`), a widok to wspólny `RasterMachineView` z `PetTemplates.xaml`.
- Lokalne ROM-y: `roms/pet/`, `roms/superpet/`. Testy: `tests/Modules/WpfApp4.Modules.Pet.Tests`, `tests/Emulation/WpfApp4.Emu.Machines.Pet.Tests`; istnieje test `ThePetHasNoPrinter`, który **trzeba świadomie zmienić** (jego założenie przestaje być prawdziwe).

## Sprzęt i protokół (**[do weryfikacji]**)

| Fakt | Jak sprawdzić |
|---|---|
| Drukarki PET-ów to urządzenie 4 na IEEE-488; `OPEN4,4` używa adresu wtórnego jak MPS-801 (0 = zwykły, 7 = „business”) | instrukcja CBM 4022/8023; zgodność z `IecPrinter` |
| PET BASIC wysyła przez IEEE-488 te same sekwencje LISTEN/SECOND/dane/UNLISTEN, które `PetIeeeBus` już obsługuje dla stacji | `PetIeeeBus` i testy stacji |
| Znaki to PETSCII (jak C64), z innym zestawem w modelach 2001 i 4000/8000 | zestawy znaków ROM-ów PET |
| 8023 jest zgodna z Epsonem częściowo; 4022 odpowiada MPS-801 | dokumentacja |

## Decyzje

| Decyzja | Rekomendacja |
|---|---|
| Profil | MPS-801 (4022) jako domyślny; MPS-803 jako drugi; opisać, że to przybliżenie |
| Opcjonalna czy zawsze | Opcjonalna (`printer-*`), jak na innych maszynach Commodore |
| Jak uogólnić sesję | `CbmEmulatorSession` przestaje wołać `CbmIecBus` wprost: abstrakcyjna operacja „podłącz/odłącz drukarkę do magistrali maszyny” (przez delegat lub małą abstrakcję) implementowana w sesjach VIC-20/Plus/4 (IEC) i PET (IEEE). Rozstrzygnąć w etapie 0 przy projektowaniu `PrinterHost` |
| Adapter | `IeeePrinter : IIeeeDevice` obejmuje ten sam rdzeń przechwytywania (zdarzenia per adres wtórny) co `IecPrinter`; nie kopiować logiki |
| SuperPET | Ta sama drukarka na obu magistralach (6502 i 6809 ma ten sam sprzęt IEEE); sprawdzić `SuperPetMachine.Create` |

## Checklista

### A. Weryfikacja
- [ ] Spisać, jak PET BASIC komunikuje się z drukarką przez IEEE-488 (sekwencje, adresy wtórne) i potwierdzić, że `PetIeeeBus` przekazuje je do urządzenia o adresie 4.

### B. Testy (czerwone)
- [ ] `IeeePrinter`: `OpenName` (nazwa nie jest wydrukiem), `SelectChannel`, `Write` dostarcza bajty per adres wtórny, `EndTransfer`, `CloseFile`; `TryRead` zawsze fałsz; limit i przepełnienie.
- [ ] `PetIeeeBus`: dołączenie drukarki jako urządzenia 4 obok stacji 8; stacja nadal działa (testy IEEE i dysku bez zmian).
- [ ] Test na ROM-ie PET (gdy lokalny): `OPEN4,4:PRINT#4,"HI":CLOSE4` daje bajty `H`, `I`, CR; ten sam test na jednym modelu 4000/8000.
- [ ] Zmieniony `ThePetHasNoPrinter` zastąpiony testem „PET ma drukarkę, a VIC-20 i PET mają jej wspólny kod”.

### C. Emulacja
- [ ] `["ieee"] = ieee` w `devices` w `PetMachine` i `SuperPetMachine`.
- [ ] `IeeePrinter` w warstwie PET; wybór urządzenia pod adresem 4 (i ewentualnie 5-7, jak w IEC, jeśli ma sens).

### D. Sesja i widok
- [ ] Uogólnienie `CbmEmulatorSession` (patrz decyzje); `SupportsPrinter` w miejsce `SupportsIecPrinter` albo oba; **testy VIC-20 i Plus/4 bez zmian asercji**, w tym mutacja „bez ponownego podłączenia po przebudowie”.
- [ ] `PetEmulatorSession`: drukarka przeżywa zmianę modelu (2001, 4032, 8032, 8096, SuperPET) i resetu.
- [ ] `PetViewModel`: `Printout` aktywne, rozszerzenia `printer-*`, `PetTemplates.xaml` z `PrinterCard`; karta „Wydruk” pojawia się po podłączeniu.
- [ ] Testy modelu widoku.

### E. MCP i dokumentacja
- [ ] Opis `emulator_control` (PET dołączony do listy), `McpServerTests`; `printers.md` (sekcja PET, wzmianka o IEEE-488 i o zmianie założenia z poprzednich etapów), `machines-roadmap.md`, `platformSpecificTodo` komputera `pet`, `validate`.

### F. Test w aplikacji (MCP)
- [ ] Tymczasowa kopia `pet`, `printer-mps801`, `OPEN4,4:PRINT#4,"PET PRINTS":CLOSE4`, bajty, karta „Wydruk”, `printer_save`; to samo na SuperPET (profil 6502); posprzątać, porównać ustawienia.

### G. Odbiór
- [ ] Definicja ukończenia z [README](README.md); commit `feat(pet): put a printer on the IEEE-488 bus`.

## Ryzyka i ograniczenia do opisania

- Największe ryzyko to uogólnienie sesji wspólnej dla VIC-20 i Plus/4: każda zmiana tam może zepsuć działającą drukarkę IEC. Dlatego ten etap jest ostatni i ma mutacyjne testy ochronne.
- Zestawy znaków PET (dwa różne) mogą wymagać własnego filtra; w pierwszej wersji PETSCII jak w C64.
- Drukarki PET-ów (4022/8023) nie są dokładnie MPS-801/803; opisać jako przybliżenie.
