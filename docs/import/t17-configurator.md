# T17 · Projektant konfiguracji maszyn: rozpoznanie

Status: **tylko rozpoznanie** (T17.01–T17.03), stan na 2026-12-04. Nie zmieniono żadnego kodu i niczego nie zatwierdzono.
Punkty w `docs/import/tasks/t17-configurator.md` nie są odhaczone (robi je użytkownik).

Najważniejsze w czterech zdaniach:

1. Cała warstwa "dane i reguły" jest już w wpfApp4 (kontrakty, walidator, plik, katalog płyt/kart/załączników, 18 presetów). Zrobiono ją w T12 według [specyfikacji warstwy kart](../emulation/specs/2026-12-02-card-resource-layer-design.md) (kroki K1-K3).
2. Brakuje trzech rzeczy: (a) **mapper** konfiguracja → sprzęt maszyny i podpięcie go do modułu PC, (b) **zapis i MCP** (kroki K4-K6 tamtego projektu: kontrakt kontrolera, pole w ustawieniach kopii, narzędzie `machine_configure`), (c) **okno projektanta** (WPF).
3. Moduł PC buduje dziś maszynę z `PcProfiles` (model + karta graficzna), a nie z konfiguracji. Żeby PS/2 25/30/30-286/50/60 i MCGA (T15) działały jako konfiguracje płyt, moduł musi umieć zbudować maszynę z `MachineConfiguration`. To najtrudniejszy kawałek T17, a nie okno.
4. Źródło (`wpf-app`) nie ma żadnej obsługi MCP dla konfiguracji. MCP trzeba zaprojektować po naszej stronie (jest już opisane w §5 projektu kart).

Źródło (tylko odczyt): `wpf-app/src/Features/WpfApp.Module.Emulator/ConfigurationDesigner` (13 plików, ok. 2,6 tys. linii) i `wpf-app/src/Emulation/Machines/WpfApp.Emu.Machines/Families/Pc/Configurations` (12 plików, ok. 1,7 tys. linii) plus `Definitions/PcDefinitions.cs`, `PcMachineDefinition.cs`.
Katalog `%LOCALAPPDATA%\WpfApp\*` (profile użytkownika źródła) nie był czytany. Uwaga: w wpfApp4 `EmulationOptions.ConfigurationsDirectory` nadal wskazuje właśnie tam (`Emu.Machines.C64/Options/EmulationOptions.cs:11`); trzeba to poprawić, zanim powstanie biblioteka profili (patrz §4).

## 1. Co projektant robi dla użytkownika (zwykłymi słowami)

- Pokazuje **płytę główną** wybranej maszyny (np. IBM PC/AT, PS/2 Model 50) z jej gniazdami rozszerzeń (ISA 8-bit, ISA 16-bit, MCA).
- Użytkownik **przeciąga karty** (grafika, dźwięk, port szeregowy, sieć, kontroler dysku) do gniazd, przenosi je między gniazdami albo wyrzuca z powrotem do palety.
- Na karcie ustawia **zworki** (adres portu, IRQ, DMA, adres ROM) jak na prawdziwej karcie. Okno liczy zasoby (porty, IRQ, DMA, pamięć) i **pokazuje konflikty** od razu, np. dwie karty na tym samym IRQ 7.
- Na złączach kart (stacja A:, dysk C:, COM, LPT, sieć) **podpina urządzenia**: obraz dyskietki, obraz dysku, folder hosta jako dysk, obraz CD, drukarka, mysz, sieć.
- Ustawia **parametry płyty**: procesor (8088/8086), pamięć RAM, zegar, wybór BIOS-u, tryb dokładnego czasowania.
- Pokazuje **podsumowanie przełączników** płyty (ile stacji, jaki monitor, koprocesor, RAM), tak jak ustawiłby je użytkownik prawdziwego komputera.
- **Zapisuje** konfigurację jako profil użytkownika, zapisuje pod nową nazwą, usuwa, cofa zmiany, importuje i eksportuje plik `.json`. Presety wbudowane (np. IBM PC 5150, PS/2 30) są tylko do odczytu; edytuje się ich kopię.
- Przy zamykaniu z niezapisanymi zmianami pyta: zapisz / odrzuć / wróć. Sam **nie uruchamia maszyny**; maszyna buduje się z zapisanej konfiguracji przy starcie.

## 2. Co jest w źródle, co ma wpfApp4, czego brakuje

Oznaczenia: **jest** = nic do roboty; **NOWY** = nowy plik; **DODATEK** = zmiana tylko dodająca w istniejącym (współdzielonym) projekcie.
`import_drift` (2026-12-04) dla `WpfApp4.Emu.Abstractions`: 37 identycznych, 6 różnych, 9 tylko w wpfApp4. Cztery z sześciu różnych to właśnie pliki konfiguracji (`MachineConfigurationContracts.cs`, `ConfigurationValidator.cs`, `ConfigurationFile.cs`, `PlacedSettings.cs`; różnią się celowo wg projektu kart), do tego `EmulationContracts.cs` i `Media/MediaContracts.cs`. **Żadnego z tych plików nie nadpisujemy kopią ze źródła.**

### 2.1 Biblioteka (bez WPF)

| Element źródła | Co robi | Co jest w wpfApp4 | Czego brakuje | Rodzaj |
|---|---|---|---|---|
| `MachineConfigurationContracts.cs` (243 l.) | Rekordy: płyta, gniazdo, karta, zworka, złącze, konfiguracja, interfejsy katalogów, walidatora i sklepu | `Emu.Abstractions/Configuration/Machines/MachineConfigurationContracts.cs` (248 l.), zmieniony wg K1 (`MaxInstances`, `Args` w `ConfigurationIssue`) | nic | jest |
| `ConfigurationValidator.cs` (197 l.) | 24 kody problemów, zasoby per egzemplarz, `ResourceArbiter` | `ConfigurationValidator.cs` (187 l.) w Abstractions, na `ConfigurationCatalog`; bez wiedzy o płytach (`ram-low` usunięte) | nic (testy: patrz 2.3) | jest |
| `ConfigurationFile.cs` (87 l.) + `ConfigurationMigration.cs` (89 l.) | Odczyt/zapis JSON, migracja schematu 1 → 2 | `ConfigurationFile.cs` (117 l.): `Parse`, `Serialize`, `Write` (atomowy), limity 1 MiB / głębokość 16 / id `[a-z0-9-]`; schemat 1 odrzucany z podpowiedzią (decyzja D3) | `Read(path)` z limitem rozmiaru **przed** odczytem (patrz §4); migracji nie przenosimy | DODATEK w `ConfigurationFile.cs` |
| `PlacedSettings.cs` (161 l.) | Zasoby ze zworek, ustawienia kart i urządzeń | `PlacedSettings.cs` (61 l., tylko zworki) | nic | jest |
| `ComponentCatalog.cs` (269 l.), `BoardCatalog.cs` (88), `AttachmentCatalog.cs` (71) | Katalogi kart, płyt (z `machine.json`), urządzeń | `Pc.Configuration/PcCards.cs`, `PcBoards.cs` (w kodzie, 9 płyt), `PcAttachments.cs`, `PcCatalogs.cs` (`Xt`, `At`, `Ps2`, `Pc386`), `ConfigurationCatalog` | nic | jest |
| `machines/configurations/pc/*.json` (18) | Presety | `Pc.Configuration/Presets/*.json` (18, zasoby osadzone), `PcPresets.cs` | nic | jest |
| `ConfigurationStore.cs` (147 l.) | Presety (tylko do odczytu) + profile użytkownika w katalogu; zapis/usuwanie/`NewId`/`Changed`; uszkodzony plik pomijany z logiem | `IConfigurationStore` (tylko interfejs, `MachineConfigurationContracts.cs:233`) | implementacja sklepu na katalogu `%LOCALAPPDATA%\WpfApp4\configurations` | **NOWY** (T17.12) |
| `BoardSwitches.cs` (120 l.) | Podsumowanie "przełączników" z konfiguracji (XT: SW1 przez `PcSwitches.Sw1`; AT/386/PS/2: wpisy CMOS) | `IBoardSwitches` (interfejs), `PcSwitches` w `Machines.Pc` (12 l., jest funkcja SW1) | klasa `BoardSwitches` (zależy od mappera) | **NOWY** w `Machines.Pc.Configuration` lub nowym projekcie mappera |
| `PcMemoryLayout.cs` (35 l.) | Podział RAM conventional/extended do CMOS i podsumowania | brak | mały plik | **NOWY** |
| `PcHardwareMapper.cs` (310 l.) | Konfiguracja → `PcHardware` / `PcAtHardware` / `Pc386Hardware`; wybór BIOS-u z kontrolą ścieżki; obrazy dysków, dyskietki, CD, drukarki | brak (T15: "to rdzeń konfiguratora") | cały mapper, przepisany pod rekordy wpfApp4 (patrz §3) | **NOWY** |
| `FolderDiskImage.cs` (188 l.) | Buduje obraz FAT16 z folderu hosta (urządzenie `hdd-folder`) | brak | jeden plik; osobna decyzja, czy w ogóle przenosić (pytanie 4) | **NOWY** (opcjonalny) |

### 2.2 Okno projektanta (WPF)

| Element źródła | Co robi | Czego brakuje | Rodzaj |
|---|---|---|---|
| `ConfigurationDesignerViewModel.cs` (1157 l.) | Cała logika: wybór konfiguracji, upuszczanie kart (`TryDropOnSlot`), złącza (`TryAttach`), zworki (`SetCardSetting`), parametry płyty, zapis/eksport/import/usuń/cofnij, pytanie o zamknięcie | do przeniesienia i rozbicia (jeden plik 1157 l. to za dużo; `AGENTS.md`: zero logiki w code-behind, napisy z resx) | **NOWY** (T17.06) |
| `ConfigurationItemViewModels.cs` (287 l.), `CardResources.cs` (71 l.) | Elementy listy, grupy parametrów, zwięzłe podsumowanie zasobów karty | przenieść | **NOWY** |
| `ConfigurationDesignerView.xaml` (550 l.) + `.xaml.cs` (171 l.), `ConfigurationWindow.xaml(.cs)` | Widok z przeciąganiem i oknem modalnym | przenieść; code-behind (171 l.) ma logikę przeciągania, trzeba ją wyprowadzić do zachowań (behaviors) lub VM, bo `AGENTS.md` dopuszcza tylko `InitializeComponent()`; kolory przez `DynamicResource`; wszystkie napisy z `Strings.resx`/`Strings.pl.resx` (źródło ma je zapisane na sztywno po polsku, także `AttachmentSettingFields`) | **NOWY** |
| `ConfigurationDialogService.cs`, `ConfigurationDialogTypes.cs`, `IConfigurationPrompts.cs`, `WpfConfigurationPrompts.cs`, `ImageNameSuggester.cs` | Otwieranie okna modalnego, pytania, podpowiedzi nazw obrazów z `images/<płyta>/` | kontrakt `IConfigurationDialogService` już jest (`ConfigurationDialogContracts.cs`); okno modalne ma być w naszej aplikacji przez `FileDialogs.Show` dla plików; podpowiedzi obrazów mają użyć biblioteki mediów wpfApp4 (do sprawdzenia w T20, `ImageLibrary` nie istnieje w wpfApp4) | **NOWY** |
| `ConfigurationDesignerServiceCollectionExtensions.cs`, `EmulatorTabViewModel.ConfigurationDialog.cs`, `Hosts/WpfApp/ConfigureArguments.cs` (`--configure`) | Rejestracja, przycisk w zakładce Emulatory, tryb wiersza poleceń | rejestracja w `App:Modules`; tryb `--configure` **pomijamy** (YAGNI; w wpfApp4 MCP i okno wystarczą) | **NOWY** (rejestracja), reszta pominięta |

### 2.3 Testy źródłowe

- Biblioteka: `AttachmentCatalogTests` (4), `BoardSwitchesTests` (5), `ConfigurationMigrationTests` (13, **nie przenosimy**), `CpuParameterTests` (11), `JumperValidationTests` (9), `PcMemoryLayoutTests` (2); do tego walidator i plik w `ConfigurationValidatorTests`/`ConfigurationFileTests` (wg projektu kart ok. 340 l.).
- UI (`test/Application/WpfApp.Tests/ViewModels/ConfigurationDesigner`, 17 plików, ok. 130 testów): VM, plik, złącza, zworki, PS/2, wybór, okno, testy wizualne (`*VisualTests`, wymagają WPF i wątku STA).
- W wpfApp4 jest `tests/Emulation/WpfApp4.Emu.Abstractions.Tests` i `tests/Emulation/WpfApp4.Emu.Machines.Pc.Configuration.Tests` (`PcCatalogTests`, `PcPresetTests`). Nie sprawdzano w tym zadaniu, które testy walidatora i pliku już tam są; przed T17.04 zrobić diff nazw testów względem źródła i przenieść tylko brakujące.
- `ConfigurationPs2Tests` (8) i `Ps2FamilyTests`/`Ps2Model30Tests` (T15) testują mapper i `Build`; tu będą potrzebne po powstaniu mappera.

## 3. Jak konfiguracja staje się działającą maszyną

### 3.1 Jak robi to źródło

1. `PcXtDefinition`/`PcAtDefinition`/`Pc386Definition` (`Definitions/PcDefinitions.cs`, 166 l.) mają jeden `Build(context, profile)`. Biorą **aktywną konfigurację** (`ActiveConfiguration(context)`), z katalogu płyt dobierają `BoardSpec` i wołają `PcHardwareMapper.ToXt` / `ToAt` / `To386`.
2. Mapper zamienia karty i podpięte urządzenia na rekord sprzętu: RAM i zegar (z listy płyty, inaczej domyślne), `Com1`/`Lpt1` z karty szeregowej/równoległej/wielofunkcyjnej, `DriveB`, dysk twardy, EGA/VGA/MCGA/MDA/Hercules, Sound Blaster, AdLib, Covox, sieć NE2000, CD-ROM, mysz PS/2, koprocesor, tryb dokładnego czasowania. Ustawienia zworek idą do `PcHardwareConfig`.
3. Wybór procesora (8088/8086) z parametru `cpu`, BIOS-u z parametru `bios` (ścieżka względem `roms/`, **nie może wychodzić poza ten katalog**, plik musi istnieć).
4. `MountMedia` wkłada obrazy (hd0, hd1, CD, dyskietka A:) wskazane w złączach; brak pliku = pusty napęd, nie błąd.
5. Dla PS/2 `Ps2BiosOverride` bierze opcjonalny `roms/<klucz>/<klucz>-bios.rom`, a bez niego zastępczy BIOS (GLaBIOS XT dla 25/30, BIOS AT dla 286).

### 3.2 Jak robi to wpfApp4 i czego trzeba

Dziś: `PcEmulatorSession` trzyma `PcProfile` (model + karta graficzna), a w `Build` (`PcEmulatorSession.cs` ok. l. 690-715) woła `PcProfiles.Hardware(...)`/`AtHardware(...)` oraz `PcMachine.Create` / `PcAtMachine.Create`. Rozszerzenia (`PcExpansions`) są scope `Copy` i zapisywane w `MachineSetting.Expansions`. Profile dla MCP to `PcProfiles.All` (`AvailableProfileIds`). `MachineSetting` nie ma pola konfiguracji.

Żeby PS/2 25/30/30-286/50/60 i MCGA były konfiguracjami płyt (decyzja właściciela z T15: profile PS/2 czekają na konfigurator), moduł potrzebuje:

1. **Źródła prawdy "konfiguracja kopii"**: `MachineConfiguration` zapisana per kopia (K4: pole `Configuration` w `MachineSetting`, `IEmulatorConfigurationController`), z domyślną konfiguracją wyprowadzoną z dzisiejszego profilu (profil `ibm-pc-5150-cga` → preset `ibm-pc-5150`), żeby istniejące kopie i ustawienia nadal się wczytywały.
2. **Mappera** `PcHardwareMapper` w wpfApp4, który tłumaczy konfigurację na **istniejące** rekordy `PcHardware` i `PcAtHardware` (oraz `Pc386Hardware` dopiero w T16). Nie kopiujemy pliku ze źródła; przepisujemy na pętlę po kartach (tak jak zapisał projekt kart), bo rekordy wpfApp4 są odchudzone (T11: 18 pól, brak MCGA, zegara, kontrolera AT). Mapper zwraca też MachineProfile (CPU, zegar) i opis BIOS-u.
3. **Pól, których rekordy sprzętu jeszcze nie mają**, a PS/2 ich wymaga (T15, wszystko DODATEK z wartościami domyślnymi = dzisiejsze zachowanie): zegar 8/10 MHz zamiast stałej `PcMachine.ClockHz`/`PcAtMachine.ClockHz` (w `PcBus` ok. 13 miejsc, gorąca ścieżka: pomiar przed/po wg `AGENTS.md`), `AtCompatibleFloppyController` (720 KB), `McgaAdapter` (T15 etap 3), RAM do 15 MB na 286.
4. **Przełączenia `PcEmulatorSession`** z `_profile` na `_configuration`: `Build` bierze sprzęt z mappera; `SelectProfile` na PC staje się "wczytaj preset i resetuj"; `AvailableProfileIds` zwraca id presetów rodziny (zachować stare id profili jako aliasy, żeby nie zepsuć testów i MCP). Moduł jeden (`pc`), a katalog jest per rodzina (`PcCatalogs.Xt/At/Ps2/Pc386`); decyzja D4 z projektu kart zostaje otwarta (pytanie 1).
5. **Rozszerzeń jako widoku obecności** (K5): `ConfigurationExpansions.Definitions` zamiast ręcznej listy `PcExpansions`. To zmienia obecne id rozszerzeń PC (`com1`, `lpt1-printer`, `serial-mouse`, `cassette`...), więc najpierw zostają obie listy, a stara znika dopiero po przeniesieniu wszystkich scenariuszy (`ExpansionCatalogTests`).
6. **Walidacji przed startem**: start lub reset z błędami walidatora jest odrzucany, działająca maszyna zostaje nietknięta (K6).
7. **Zapisu stanu**: `PcSaveState` ma odmówić dla konfiguracji, których nie umie zapisać (MCGA, karty bez migawki), jak dziś dla EGA i XT-IDE w XT.

Wniosek: PS/2 jako **konfiguracje** = T17.04 (mapper) + K4/K5 + T15 etapy 1-3 (sprzęt). Okno projektanta nie jest do tego potrzebne, wystarczy MCP; okno można zrobić na końcu.

## 4. Bezpieczeństwo: pliki konfiguracji to dane niezaufane (T17.11)

Plik `.json` może pochodzić z internetu albo z innej instalacji. Zasady:

| Zagrożenie | Stan | Co zrobić |
|---|---|---|
| Wielki plik | `Parse(string)` odrzuca > 1 MiB, ale tekst jest już w pamięci | `Read(path)`: najpierw `FileInfo.Length` (limit `MaxBytes`), czytać strumieniem z limitem; odmowa dla plików specjalnych (urządzenia `\\.\`, nazwy zarezerwowane) |
| Głębokie zagnieżdżenie | `MaxDepth = 16` | jest; dodać test |
| Liczby elementów | brak limitów | limit liczby kart (np. 32), złączy, wpisów `Parameters`/`Settings` (np. 64) i długości tekstu (np. 260 dla ścieżki, 64 dla id) |
| Identyfikatory | regex `[a-z0-9-]` dla `id`, `boardKey`, `componentId`, `slotId`, `attachmentId` | jest; `Settings`/`Parameters` (wartości) nie są sprawdzane w pliku, tylko w walidatorze względem zworek; dodać test, że wartość spoza opcji nie przechodzi |
| Ścieżki obrazów (`image`, `path`, `output`, `host`) | maszyna rozwiązuje je przy montażu | **zabronić ścieżek bezwzględnych i `..` w pliku**; ścieżka względna liczona od katalogu obrazów kopii; bezwzględną wybiera tylko użytkownik w oknie (`FileDialogs.Show`), nie plik. Montaż tylko przez `IMediaHolder`/`MediaLocks`/`MediaFileVersion` (AGENTS.md); brak pliku = pusty napęd z powiadomieniem |
| Parametr `bios` | źródło sprawdza, że ścieżka zostaje w `roms/` | zachować dokładnie tę kontrolę (porównanie po `GetFullPath`, także dowiązania symboliczne) i dodać test z `..\..` |
| `hdd-folder` (folder hosta jako dysk) | źródło buduje obraz z dowolnego katalogu | **nie przenosić na razie** (pytanie 4): odczyt dowolnego folderu hosta przez plik z sieci to wyciek danych |
| `serial-host` (`host`: plik / TCP / port) i sieć (`net-slirp`, `net-hub`) | źródło przyjmuje tekst z pliku | wartość z pliku **nie otwiera** TCP ani portu: zgoda użytkownika jak w `modem-tcp` (pole zgody w panelu, nie w pliku); MCP nie ustawia zgody |
| Nadpisanie presetu / cudzego pliku | źródło: id presetu zajęte = pomija profil | zachować; zapis tylko do katalogu biblioteki, nazwa pliku z id po walidacji regexem, nigdy ze ścieżki z pliku |
| Zapis | `.tmp` + `File.Move` | jest; dodać: zapis nie podąża za dowiązaniem poza katalog biblioteki |
| Katalog biblioteki | `EmulationOptions.ConfigurationsDirectory` wskazuje `...\WpfApp\configurations` (katalog źródła!) | poprawić na `WpfApp4\configurations` przed T17.12; **nie importować hurtem** profili źródła (import pojedynczo przez `machine_configure load filePath`) |

Testy do dodania w T17.11: za duży plik (przed odczytem), głębokość 17, 33 karty, `image: "..\\..\\Windows\\x"`, `image: "C:\\x"`, `bios: "..\\x"`, id z wielkimi literami/spacją, plik z BOM i z dwoma kluczami `id`, zablokowany plik, plik tylko do odczytu przy zapisie.

## 5. Plan etapowy, MCP, ryzyka

Kolejność wynika z tego, co blokuje T15. Każdy etap to osobny commit z zielonym buildem (`dotnet build WpfApp4.slnx --nologo -v minimal`, potem testy z filtrem). Zadania T17.xx w nawiasach.

### Etap A: zapis i kontrakt kontrolera (K4 z projektu kart)

1. `src/WpfApp4.Abstractions/Services/EmulatorExtensionContracts.cs`: `IEmulatorConfigurationController` (`Catalog`, `Configuration`, `ActiveConfiguration`, `SetConfiguration`). DODATEK.
2. `src/WpfApp4.Abstractions/Configuration/UserSettings.cs`: 5. pole `string? Configuration = null` w `MachineSetting` (**uwaga**: dziś rekord ma też `FirstUseDone`; nowe pole dopisać na końcu z wartością domyślną). `MachineInstances.cs`: odtwarzanie po profilu, zapis przy zmianie.
3. `ConfigurationFile.Read(path)` z limitem rozmiaru (T17.11).
4. Testy: `MachineInstancesTests` (zapis per kopia, stary ustawienie bez pola, uszkodzony JSON w logu), `ConfigurationFileTests` (limity z §4).

### Etap B: mapper i podpięcie modułu PC (T17.04, T17.05)

1. **NOWY** `src/Emulation/WpfApp4.Emu.Machines.Pc.Configuration/PcHardwareMapper.cs`? Mapper zna `PcHardware`/`PcAtHardware` z `Emu.Machines.Pc`, a ten projekt nie może odwoływać się do `Pc.Configuration`, jeśli ta zależność idzie w drugą stronę. Do sprawdzenia przy starcie etapu; jeśli kolizja, **NOWY** projekt `WpfApp4.Emu.Machines.Pc.Mapping` (net10.0, bez WPF). Rekomendacja: sprawdzić i zdecydować w T17.04.
2. `PcMemoryLayout.cs`, `BoardSwitches.cs` (NOWE, przeniesione z testami `BoardSwitchesTests`, `PcMemoryLayoutTests`, `CpuParameterTests`).
3. DODATKI w `Emu.Machines.Pc` z T15 (zegar, kontroler 720 KB, MCGA później); pomiar `PcBus.Advance` przed/po z tą samą metodą, wynik w commicie.
4. `PcEmulatorSession`: `Build` z mappera; domyślna konfiguracja z dzisiejszego profilu (zgodność wsteczna); `PcProfiles` zostaje jako alias do presetów, dopóki testy go używają.
5. Testy: mapper dla 5150/5160/5170 daje te same rekordy co `PcProfiles.Hardware`/`AtHardware` (test równoważności), potem dla PS/2 (po T15). Istniejące testy modułu PC muszą przejść bez zmian.
6. `import_verify` zielone (T17.05).

### Etap C: MCP `machine_configure` i most do rozszerzeń (K5, K6; T17.07, T17.12 część MCP)

- Narzędzie `machine_configure` (osobne od `emulator_control`): `get`, `set`, `apply`, `revert`, `load` (`presetId` albo `filePath`), `save` (`filePath`), plus `delete`/`list` dla biblioteki profili. Wszystko wg §4 projektu kart. `get` zwraca karty z gniazdami, zworki, zasoby szesnastkowo, złącza, `issues` (kod, treść w języku UI), `freeSlots`, `resetPending`, a z `includeCatalog` także katalog opcji.
- **Wymóg AGENTS.md**: każda funkcja projektanta (dodanie/usunięcie karty, zworka, urządzenie na złączu, parametr płyty, zapis/usuń/importuj/eksportuj, podsumowanie przełączników) ma być osiągalna i obserwowalna przez MCP; kontrakt w `EmulatorExtensionContracts.cs`. Projekt `set` jako pełna zamiana konfiguracji (D5); jeśli agenci MCP będą mieli kłopot z edycją JSON, dopisać operacje `place`, `jumper`, `attach`.
- Pliki: `EmulatorExtensionContracts.cs`, `ExpansionInfo.cs` (nowe wartości enumów `Configuration`, `Isa`, `Mca`), `ConfigurationExpansions.cs`, `McpServerHostedService.cs`, `Services/Mcp/ConfigurationPayload.cs` (czysta funkcja), klucze `ConfigIssue_*` i `Pc_Unavailable_*` w obu `.resx`. Zmiany w `McpServerHostedService.cs` i `.mcp.json` opisać w `AGENTS.md` (lista narzędzi).
- Okno projektanta musi korzystać z tych samych usług co MCP (ten sam walidator i sklep), żeby nie było dwóch ścieżek.
- Zapis profili użytkownika: `ConfigurationStore` w `%LOCALAPPDATA%\WpfApp4\configurations`, `Changed`, `NewId`, uszkodzony plik pomijany z wpisem w logu.

### Etap D: okno projektanta (T17.06)

- Nowy moduł `src/Modules/WpfApp4.Modules.Configurator` (wpis w `App:Modules` w `appsettings.json`, `PcModule` bez zmian), VM podzielone na: płytę i gniazda, paletę, zworki, złącza, parametry, plik/biblioteka. `Strings.resx`/`Strings.pl.resx` dla każdego napisu, `DynamicResource`, `[ObservableProperty]`/`[RelayCommand]`, `[LoggerMessage]`. Przeciąganie przez zachowania/zdarzenia WPF bez logiki w code-behind.
- Moduł wymaga widoku `ConfigurationCatalog` z DI modułu PC (uwaga na `ModuleAssemblyLoadContext`: współdzielone są tylko `WpfApp4.Abstractions` i `WpfApp4.Emu.Abstractions`; katalog jest instancją typu współdzielonego, więc OK, ale moduł UI nie może odwoływać się do typów `Pc.Configuration` wprost; test jak `ExpansionCatalogTests`).
- Testy: VM bez WPF (xUnit); testy wizualne tylko jeśli wątek STA jest już używany w testach wpfApp4.

### Etap E: zamknięcie (T17.08–T17.10)

- W działającej aplikacji przez MCP: `machine_configure get` na świeżej kopii PC, włożenie karty z konfliktem (`issues`), poprawa zworki, `apply` (reset), boot, zrzut ekranu; regresja pozostałych modułów (`app_get_state`, `logs_read`). Plik z `..\` w `image` musi być odrzucony.
- Aktualizacja `docs/architecture.md`, [specyfikacji warstwy kart](../emulation/specs/2026-12-02-card-resource-layer-design.md) (status K4-K6), `machine-capabilities-checklist.json` i `machines-roadmap.md` (przez `scripts/emulation-checklist.ps1`; tylko to, co potwierdzone w kodzie), `AGENTS.md` (`machine_configure`). Osobny commit tylko z T17.

### Ryzyka

- **Rozmiar**: samo okno to ok. 2,6 tys. linii źródła, a moduł PC zmienia sposób budowy maszyny. Rekomendacja: etapy A-C dają konfigurowalne PC przez MCP bez UI i odblokowują T15; okno (D) dopiero po nich.
- **Gorąca ścieżka**: zegar 8/10 MHz w `PcBus` i flagi MCGA/FDC. Zero kosztu przy wyłączonych funkcjach, dowód pomiarem przed/po (AGENTS.md, benchmarki `PcBus`).
- **Zgodność wsteczna**: istniejące kopie PC z `ProfileId` i `Expansions` w `settings.json` muszą się wczytać; id rozszerzeń PC nie mogą zniknąć bez aliasu.
- **Różnice kodu**: cztery pliki konfiguracji w Abstractions różnią się od źródła; każda zmiana tylko ręcznie i tylko dodająca.
- **Duplikacja ze źródłem**: kopie z `WpfApp.` na `WpfApp4.` bez zrozumienia reguł dały już raz błędy (T11); mapper przepisujemy, nie kopiujemy.
- **BIOS PS/2**: IBM PS/2 BIOS-ów nie ma; PS/2 jedzie na GLaBIOS (25/30) i BIOS AT (286) z opisem `partial` w checkliście (T15). Konfigurator tego nie zmienia.
- **MCA**: płyty 50 i 60 mają gniazda `mca`, ale katalog nie ma kart MCA; w projektancie gniazda MCA są puste i walidator zwraca `bus-mismatch` dla kart ISA.
- **Testy wizualne** (`*VisualTests`) źródła zależą od WPF i STA; przenosić tylko jeśli infrastruktura już jest.
- **Prywatność**: `EmulationOptions.ConfigurationsDirectory` wskazuje na katalog `WpfApp`; nie czytać go, poprawić domyślną ścieżkę (§4).

## Etap A: zrobione / nie zrobione (2026-12-04)

Zrobione (dodatkowo, istniejące testy zielone, bez commita):

- `IEmulatorConfigurationController` (`EmulatorExtensionContracts.cs`).
- `MachineSetting.Configuration` (5. i ostatnie pole z wartością `null`); `MachineInstances` odtwarza je po profilu, przed rozszerzeniami, i zapisuje przy zmianie. Stary `settings.json` bez pola się wczytuje; nieczytelny tekst zostaje w ustawieniach i trafia do logu.
- `ConfigurationFile.Read(path)` (`FileInfo` przed odczytem, strumień z limitem, odmowa nazw urządzeń, plik zablokowany = `ConfigurationFileException`); limity z §4; zakaz ścieżek bezwzględnych i `..` w `image`/`path`/`output`/`host`/`hardDiskImage`/`floppyAImage`/`bios`; `ResolveBios`; BOM; zdublowane klucze odrzucane; identyfikator kończy się dokładnie na `[a-z0-9-]` (`\z`).
- `ConfigurationStore` (`WpfApp4.Abstractions/Services`): presety tylko do odczytu + pliki `<id>.json`, zapis tmp + `Move`, odmowa zapisu przez dowiązanie `.tmp`, uszkodzony plik pominięty z logiem, `Changed`, `NewId`. `EmulationOptions.ConfigurationsDirectory` wskazuje `WpfApp4\configurations`.
- Testy: `ConfigurationFileTests` (+ limity z §4), `ConfigurationStoreTests`, `MachineInstancesTests` (3 nowe, atrapa maszyny), `EmulationOptionsTests`.
- Zmiana presetu `generic-pc-386.json`: `hdd-folder` miał `path` `../media/dos/shared` (`..` jest teraz zabronione w pliku); jest `generic-pc-386/shared` (względem katalogu obrazów).

Nie zrobione: rejestracja `ConfigurationStore` w DI (czeka na moduł PC, etap B/C), implementacja kontrolera w module PC, `machine_configure`, wywołanie `ResolveBios` (mapper, etap B), `import_verify`. Sklep nie widzi zmian plików z zewnątrz do następnego zapisu lub `Refresh()`.

## Decyzje właściciela (2026-12-04)

1. Najpierw konfiguracje przez MCP (etapy A-C), okno projektanta w etapie D.
2. Identyfikatory profili PC robimy od nowa, w czysty sposób: bez aliasów starych id; zapisane kopie maszyn trzeba zmigrować lub zastąpić.
3. `hdd-folder` przenosimy od razu, z zabezpieczeniami z sekcji 4 (ścieżki, zgoda użytkownika, brak wyjścia poza wskazany folder).
4. Biblioteka: osobny katalog plików konfiguracji + pole w settings.json; import profili ze źródła tylko pojedynczo.
5. Jeden moduł PC (domyślna odpowiedź, nie pytano).

## 6. Pytania do właściciela (max 5, z rekomendacją)

1. **Jeden moduł PC z czterema katalogami, czy moduł na rodzinę (XT/AT/PS/2/386)?** (D4 projektu kart.) Rekomendacja: zostać przy jednym module `pc` i wybierać katalog z płyty konfiguracji; osobne moduły dopiero, gdy rodzina dostanie własną stronę.
2. **Czy robić okno projektanta od razu, czy najpierw konfiguracje przez MCP (etapy A-C)?** Rekomendacja: najpierw A-C (PS/2 jako konfiguracje bez UI), okno w etapie D po sprawdzeniu, że MCP wystarcza do testów.
3. **Czy stare id profili PC (`ibm-pc-5150-cga` itd.) zostają jako aliasy presetów?** Rekomendacja: tak, bo są w zapisanych ustawieniach i w testach; usunąć po jednym wydaniu.
4. **Czy przenosić `hdd-folder` (dysk z folderu hosta, `FolderDiskImage`)?** Rekomendacja: nie w pierwszej wersji (ryzyko odczytu dowolnego folderu z pliku z sieci); wrócić po decyzji o zgodzie użytkownika jak przy `modem-tcp`.
5. **Czy biblioteka profili użytkownika ma być osobnym katalogiem (`%LOCALAPPDATA%\WpfApp4\configurations`, wiele plików), czy tylko pole w `settings.json` per kopia?** Rekomendacja: oba: pole per kopia (aktywna konfiguracja) i katalog dla nazwanych profili do wielokrotnego użytku; import profili źródła tylko pojedynczo.

## 7. Podsumowanie

- Już jest: kontrakty, walidator, plik (limity 1 MiB, głębokość 16, id `[a-z0-9-]`), katalog 9 płyt i kart, urządzenia i 18 presetów (w tym 5 PS/2), `ConfigurationCatalog`, interfejsy sklepu, przełączników i okna.
- Brakuje: mapper (`PcHardwareMapper`), `BoardSwitches`, `PcMemoryLayout`, sklep na katalogu, `Read(path)` z limitem przed odczytem, kontroler i pole konfiguracji w `MachineSetting`, narzędzie MCP `machine_configure`, moduł okna.
- Moduł PC buduje dziś z `PcProfiles`; PS/2 jako konfiguracje wymagają mappera i dodatków T15 (zegar 8/10 MHz, kontroler 720 KB, MCGA), nie okna.
- Zasada nadrzędna: nie nadpisywać czterech plików konfiguracji w Abstractions (różnią się od źródła); mapper przepisać, nie kopiować.
- Bezpieczeństwo: pliki traktować jako niezaufane (limity przed odczytem, zakaz ścieżek bezwzględnych i `..`, brak `hdd-folder`, sieć tylko za zgodą użytkownika).
- Źródło nie ma MCP dla konfiguracji; kontrakt i narzędzie (`machine_configure`) opisuje [specyfikacja warstwy kart](../emulation/specs/2026-12-02-card-resource-layer-design.md), §4–§6.
- Kolejność: A (zapis, kontrakt) → B (mapper, moduł PC) → C (MCP) → D (okno) → E (zamknięcie).
- Ryzyka: rozmiar okna (ok. 2,6 tys. l.), gorąca ścieżka `PcBus`, zgodność wsteczna ustawień, brak BIOS-u PS/2.
- Do decyzji: pytania 1-5 w §6.

## Etap B1: mapper (2026-12-04, bez UI, moduł PC jeszcze z `PcProfiles`)

Zrobione (dodatkowo, bez commita; nic w gorącej ścieżce, `PcProfiles` bez zmian):

- **Gdzie**: nowy projekt `src/Emulation/WpfApp4.Emu.Machines.Pc.Mapping` (net10.0, bez WPF; w `WpfApp4.slnx`) z testami `tests/Emulation/WpfApp4.Emu.Machines.Pc.Mapping.Tests`. Zależności: `Emu.Abstractions`, `Machines.Pc`, `Pc.Configuration`. Kolizji nie ma (`Machines.Pc` nie zna `Pc.Configuration` i odwrotnie), ale mapper w jednym z nich wciągnąłby maszynę do katalogu danych albo katalog do maszyny, więc osobny projekt jest czystszy.
- `PcHardwareMapper`: `Map(catalog, configuration, hardDiskImage, secondHardDiskImage)` waliduje (nieznana płyta, nieznana karta, błędy walidatora = `PcMappingException`), wybiera rodzinę po parametrze `cpu` (8088/8086 = `PcHardware`, 80286 = `PcAtHardware`, 80386 = odmowa do T16) i zwraca `PcMapping` (płyta, CPU, zegar płyty, rekord, lista `Gaps`). Osobno: `ToXt`, `ToAt`, `Processor`, `RamKb`, `ClockHz`, `HardDiskImage`, `FloppyAImage`, `Gaps`, `BiosPath(romDirectory, configuration)` (przez `ConfigurationFile.ResolveBios`: `..`, ścieżka bezwzględna i dowiązanie poza `roms/` odrzucone, brak pliku = błąd, pusty parametr = null).
- `BoardSwitches` (XT: SW1 z `PcSwitches.Sw1`; AT: wpisy w stylu CMOS; PS/2 i 386 zwracają pustą listę do T15/T16) i `PcMemoryLayout`. Napisy to polskie literały jak w źródle; przeniesienie do resx w etapie D.
- Testy (65): równoważność z `PcProfiles` (XT: wszystkie 10 profili 5150/5160 x 5 kart wideo, pełna równość rekordu; AT: profile EGA i VGA), presety 5150/5160/5170 w całości = rekord profilu + wypisane różnice (COM1, LPT1, mysz szeregowa, kaseta, exacttiming, koprocesor), brak pliku obrazu = brak dysku, jumpery, PS/2 30 i 30-286, odmowa 386, nieznana płyta/karta, błędy walidatora, `bios` w `roms/`, testy przeniesione z `BoardSwitchesTests`, `CpuParameterTests`, `PcMemoryLayoutTests` (xUnit, bez FluentAssertions).
- Różnice wobec źródła: SW1 dla CGA to `0x6D`, nie `0x6F` (rekord XT nie ma bitu koprocesora); `EgaAdapter` jest ustawiane też dla VGA (rekordy wpfApp4 mówią "VGA zamiast EGA"); `DriveBType` jest null bez stacji B.
- Znalezisko: w konfiguracji karta VGA (C0000-C95FF) nakłada się na ROM XT-IDE pod domyślnym C8000 (`memory-overlap`); `PcProfiles` tego nie sprawdza. Test przesuwa ROM na CA000.

### TODO: czego rekordy sprzętu jeszcze nie wyrażają (mapper zgłasza w `Gaps`, niczego nie udaje)

Wszystkie to dodatki do `Emu.Machines.Pc` z wartościami domyślnymi = dzisiejsze zachowanie; zegar i FDC dotykają gorącej ścieżki (pomiar `PcBus` przed/po, AGENTS.md).

- [ ] `clock`: zegar 8 MHz (PS/2 25/30) i 10 MHz (30-286, 50, 60) z płyty; maszyny mają stałe `PcMachine.ClockHz`/`PcAtMachine.ClockHz`. (T15 etap 1)
- [ ] `fdc-720k`: stacja 3,5" 720 KB i kontroler planarny PS/2; `PcHardware` nie ma kontrolera zgodnego z AT. (T15)
- [ ] `fdc-at-compatible` (XT): kontroler AT-owy/GLaDISK na płycie XT. (T15)
- [ ] `mcga`: karta MCGA PS/2 25/30; brak pola i adaptera. (T15 etap 3)
- [ ] `coprocessor` (XT): 8087 w `PcHardware`; AT ma pole `Coprocessor`.
- [ ] `at-peripherals`: kaseta, LPT1, Covox, drukarka, port gier na `PcAtHardware`.
- [ ] `network`, `cdrom`: NE2000 i CD-ROM (rekordy nie mają pól; źródło ma `Ne2000Config`, `CdRom`).
- [ ] `hdd-folder`: decyzja właściciela nr 3 (przenosić z zabezpieczeniami z §4); w B1 nie przeniesione.
- [ ] `jumpers`: porty/IRQ/DMA SB, COM i LPT inne niż stałe w rekordach (jedyny wyjątek: okno ROM XT-IDE = `XtIdeRomAddress`).
- [ ] Ustawienia zworek dla urządzeń (`PcHardwareConfig` w źródle) i `Pc386Hardware` (T16).
- [ ] Podpięcie modułu PC (B2): `PcEmulatorSession.Build` z mappera, nowe id profili bez aliasów (decyzja właściciela nr 2), odmowa startu przy niepustych `Gaps`, których maszyna nie umie, `import_verify`.

## Etap B2: moduł PC z konfiguracji (2026-12-04, bez commita)

Zrobione:

- **Nowe id profili, bez aliasów** (decyzja 2): `PcProfiles` usunięte. Profile MCP (`select_profile`) to 12 presetów podstawowych `PcModuleConfigurations.Basic`: `pc5150-{cga,mda,hercules,ega,vga}`, `pc5160-{...}`, `pc5170-{ega,vga}`. Preset podstawowy to płyta + karta wideo + stacje (z presetów `ibm-pc-5150/5160/5170` bez hdc, multiio, kasety, koprocesora, dokładnego taktowania i obrazu dysku), więc daje dokładnie ten sprzęt co dawny profil. Domyślny: `pc5150-cga`. Katalog modułu (`PcModuleConfigurations.Catalog`): płyty XT, AT i PS/2 (386 nie, brak rekordu), wszystkie karty, presety podstawowe i wbudowane.
- **Sesja z konfiguracji**: `PcEmulatorSession` trzyma `MachineConfiguration` (`Configuration`), a `EnsureBuilt` mapuje ją (`PcStartCheck.Run` = walidator + mapper) i buduje `PcMachine`/`PcAtMachine`. `ActiveConfiguration` to to, z czego zbudowano działającą maszynę. `SetConfiguration` tylko zapisuje (maszyna bierze ją przy następnym włączeniu lub resecie); `SelectProfile` ładuje preset podstawowy i przebudowuje od razu (jak dawniej). Odrzucony reset nie rusza działającej maszyny.
- **Odmowa, nie degradacja**: błędy walidatora (`Pc_Error_ConfigInvalid`) albo niepuste `Gaps` mappera (`Pc_Error_ConfigUnsupported`, lista braków po ludzku `Pc_Gap_*`) odrzucają start; wpis w logu (`[LoggerMessage]`), tekst w notatce widoku (`MachineNoteText`), `ConfigurationRefusal` w sesji. Nowy gap `bios`: parametr `bios` wybiera plik BIOS, moduł czyta tylko stałe pliki, więc nie udaje.
- **Kontroler**: `PcViewModel` implementuje `IEmulatorConfigurationController` (`Catalog`, `Configuration`, `ActiveConfiguration`, `SetConfiguration`; `false` dla płyty spoza katalogu). `MachineInstances` zapisuje i odtwarza tekst konfiguracji per kopia (etap A). `ConfigurationStore` (+ `IConfigurationStore`) zarejestrowany w DI przez `PcModule` (katalog `%LOCALAPPDATA%\WpfApp4\configurations` albo `Emulation:ConfigurationsDirectory`).
- **Zapisany stary id**: `MachineInstances.Open` loguje ostrzeżenie i pokazuje powiadomienie (`Machine_ProfileFallback`), kopia zostaje na domyślnym profilu, a id w ustawieniach jest nadpisywane.
- **Nakładanie ROM XT-IDE z VGA**: domyślne okno zworki `rom` karty `hdc` to teraz CA000 (było C8000, które nachodziło na BIOS VGA C0000-C95FF, `memory-overlap`); mapper bez karty `hdc` też daje CA000. Zmienia to adres ROM XT-IDE w działającej maszynie (sprawdzone z prawdziwym GLaBIOS i ROM-em XT-IDE: test `RealBios_FindsTheXtIdeRomAtItsNewWindow` dla `pc5150-cga` i `pc5160-vga`; bez sprawdzenia w działającej aplikacji przez MCP). `PcHardware` i `PcBus` bez zmian (domyślne C8000 w rekordzie zostaje; sesja zawsze podaje adres z mappera), więc bez pomiaru gorącej ścieżki.
- **Rozszerzenia**: `hdc`, `adlib`, `sb`, `parallel-covox`, `game-joystick`, `com1`, `serial-mouse`, `lpt1-printer`, `cassette` zostają przełącznikami sesji. `SetConfiguration` i `SelectProfile` tylko włączają to, co konfiguracja sama zawiera; nic nie wyłączają. Włączenie lub wyłączenie rozszerzenia nie przepisuje konfiguracji (most K5 w etapie C): zapisana konfiguracja i `MachineSetting.Expansions` razem odtwarzają stan.

Nie zrobione:

- `hdd-folder` (przeniesienie później, decyzja 3), zegar 8/10 MHz, kontroler 720 KB, MCGA, koprocesor na XT, urządzenia AT-owe, sieć, CD-ROM, zworki inne niż domyślne: nadal w `Gaps`, więc presety PS/2 i `ibm-pc-5150/5160/5170` ze świata JSON są przy starcie odrzucane z listą braków (nie ma ich na liście profili MCP, wchodzą przez `SetConfiguration` / w etapie C przez `machine_configure load`).
- `machine_configure` (etap C), okno projektanta (etap D), `import_verify` (nie uruchamiany na prośbę).
- Zapis stanu PC dla konfiguracji spoza presetów podstawowych: stan nosi id konfiguracji; wczytanie obsługuje bieżącą i presety podstawowe, inne id kończy się `InvalidDataException`.

## Etap C: MCP `machine_configure` i most do rozszerzeń (2026-12-04, bez commita)

Zrobione:

- **Narzędzie `machine_configure`** (`src/WpfApp4/Services/Mcp/MachineConfigureTool.cs`, wywołane z `McpServerHostedService`): `get` (karty z gniazdem, zworki z opcjami, zasoby jako zakresy szesnastkowe, złącza z podpiętym urządzeniem, `freeSlots`, `valid`, `issues` z kodem i tekstem w języku UI, `resetPending`, `refusal`, z `includeCatalog` także katalog kart pasujących do płyty), `set` (pełna zamiana JSON; zapisuje także konfigurację z błędami), `apply`, `revert`, `load` (`presetId` albo `filePath`), `save`, `list`, `delete`. Dodane też małe operacje `place`, `remove`, `jumper`, `attach`, `detach` (agent nie musi składać całego JSON; ten sam kod `ConfigurationEdits` w `Emu.Abstractions` ma służyć oknu projektanta).
- **Bezpieczeństwo**: każdy zapis (także z operacji) idzie przez `ConfigurationFile.Serialize` + `Parse`, więc obowiązują limity i zakaz ścieżek bezwzględnych i `..`. `load filePath` wymaga ścieżki bezwzględnej `.json` i czyta ją przez `ConfigurationFile.Read` (limit rozmiaru przed odczytem). `save` zapisuje tylko w katalogu biblioteki (`ConfigurationStore.LibraryDirectory`); `filePath` poza nim jest odrzucony, nazwa pliku to id po walidacji regexem. Nie ma wyboru pliku przez okno: MCP podaje ścieżkę wprost, więc `file_dialog` nie jest potrzebny. Urządzenia `serial-host`, `net-slirp`, `net-hub` z pliku są tylko zapisane (nic w module PC ich nie czyta) i odpowiedź przypomina, że zgodę na połączenie daje użytkownik w panelu; MCP jej nie ustawia.
- **Zasady `machineId`** jak w `emulator_control`: instancja (`pc`, `pc-2`), nieznany typ jest dodawany przez akcję zmieniającą; `get`, `save`, `list`, `delete` niczego nie dodają. Maszyna bez warstwy: `Emulator 'c64' does not implement IEmulatorConfigurationController.`
- **`apply`**: błędy walidatora odrzucają akcję przed resetem (pierwsze trzy, po ludzku); potem reset, a odmowa maszyny (np. braki sprzętu, `Gaps`) wraca jako lokalizowany tekst z nowego `IEmulatorConfigurationController.ConfigurationRefusal` (`PcViewModel` zwraca opis odmowy). Wyłączona maszyna: wynik z notatką, konfiguracja wejdzie przy włączeniu. `resetPending` znaczy: działająca maszyna została zbudowana z innej konfiguracji (wyłączona nie jest "oczekująca").
- **Most K5** (zakres `ExpansionScope.Configuration`, `ExpansionBus.Isa`/`Mca` dodane do enumów): dziewięć rozszerzeń PC przepisuje konfigurację (`PcExpansionConfiguration` w `Machines.Pc.Mapping`, czysta funkcja z testami): `hdc`, `adlib`, `sb`, `cassette` = karta w pierwszym wolnym gnieździe; `com1` = karta `serial`; `serial-mouse` = urządzenie na złączu COM; `lpt1-printer` i `parallel-covox` = urządzenie na porcie równoległym (karta `parallel` dokładana, gdy jej brak); `game-joystick` = karta `multiio` z joystickiem. Zmiana, która dodałaby błąd walidatora, jest odrzucona (`Pc_Unavailable_*` z powodem w `expansions`). Flagi sesji (`HasAdLib` itd.) wynikają teraz z konfiguracji (przypisanie, nie `|=`), więc urządzenie, którego konfiguracja nie ma, nie wraca po restarcie; te dziewięć nie wchodzi już do `MachineSetting.Expansions` (tylko `drive-a-write`/`drive-b-write`), a stan odtwarza zapisana konfiguracja kopii.
- **Konsekwencje mostu (do wiedzy użytkownika)**: `game-joystick` dokłada kartę wielofunkcyjną, która ma też COM1 i LPT1 (jak prawdziwa), więc po włączeniu pojawia się też `com1`, którego nie da się wyłączyć osobno (powód `Pc_Unavailable_BuiltIn`); odwrotnie, przy zamontowanej karcie `serial` joystick jest odrzucony jako konflikt (`io-overlap`). `select_profile` ładuje preset i zastępuje konfigurację, więc dokładane wcześniej urządzenia znikają (dawniej zostawały).
- **Teksty**: `ConfigIssue_<kod>` (27 kodów) i `Pc_Unavailable_*` w `Strings.resx` i `Strings.pl.resx` (test sprawdza oba języki). `[LoggerMessage]` dla każdego wywołania narzędzia.
- **Testy**: `ConfigurationEditsTests` (Pc.Mapping.Tests: edycje i most), `ConfigurationPayloadTests` i 8 testów `MachineConfigure_*` w `McpServerTests` (schemat, get, set, apply, nieznana płyta i preset, place/attach/detach, plik z `..\`, biblioteka), 5 testów mostu w `PcConfigurationTests`.

Nie zrobione: okno projektanta (etap D), `import_verify` (nie uruchamiany), ustawianie parametrów płyty (`ramKb`, `clockHz`, `parameters`) osobną operacją (tylko przez `set`), podniesienie `MaxInstances` kart.


## Etap D: okno projektanta (2026-12-04, bez commita)

Zrobione:

- **Moduł** `src/Modules/WpfApp4.Modules.Configurator` (id `configurator`, kolejność 73, wpis w `App:Modules`, kafelek-zakładka na stronie startowej `Nav_Configurator`, komenda `nav.configurator`). Zna tylko `WpfApp4.Abstractions` i `WpfApp4.Emu.Abstractions` (test sprawdza, że jego zestaw nie odwołuje się do `WpfApp4.Emu.Machines.*`); katalog bierze z `IEmulatorConfigurationController.Catalog` wybranej kopii maszyny.
- **Jedna ścieżka z MCP**: wspólny kod przeniesiony do `WpfApp4.Abstractions/Services/ConfigurationWorkflow.cs` (zapis po kontroli pliku, `Apply` z odmową walidatora i maszyny, `Revert`, wczytanie presetu i pliku, zapis i usuwanie w bibliotece, `Export`, teksty zgłoszeń `ConfigIssue_*`, nazwy kart). `MachineConfigureTool` i `ConfigurationPayload` wołają to samo, a `ConfigurationEdits` (place, remove, jumper, attach, detach) jest wspólne. Dodane `ConfigurationEdits.SetBoard` i `SetParameter` oraz akcje MCP `board` (`ramKb`, `clockHz`) i `parameter` (`key`, `value`), żeby okno nie miało nic, czego MCP nie ma.
- **Widok**: wybór kopii maszyny (lista z `MachineInstances`, ta sama co `machineId` w MCP), gniazda z kartami i zasobami (hex), paleta kart z powodem, dla którego karty nie da się teraz dodać, zworki i złącza wybranej karty, RAM, zegar i parametry płyty (cpu, bios), lista problemów walidatora w języku UI, wolne gniazda, status "zbudowana z tej konfiguracji / wymaga resetu", Zastosuj (reset, z tekstem odmowy maszyny), Cofnij, Odśwież i biblioteka (preset lub profil: wczytaj, zapisz, usuń; import i eksport jednego pliku przez `FileDialogs.Show`, więc `file_dialog` MCP je obsługuje). Każda zmiana zapisuje się w maszynie od razu (jak w MCP); maszyna bierze ją przy Zastosuj.
- **Zasady UI**: ViewModel z `[ObservableProperty]`/`[RelayCommand]`/`[LoggerMessage]`, code-behind tylko `InitializeComponent()`, `DynamicResource`, wszystkie napisy w `Strings.resx` i `Strings.pl.resx` (`Configurator_*`, `Nav_Configurator`, `Cmd_GoConfigurator`), `AutomationId` na elementach (`ConfigApplyButton`, `ConfigSlotsList`, `ConfigPaletteList`, `ConfigJumper_<klucz>` ...).
- **Testy**: `tests/Modules/WpfApp4.Modules.Configurator.Tests` (22: wiersze i paleta, dodanie karty do wybranego lub pierwszego wolnego gniazda, odmowa, wyjęcie, zworka, złącze, RAM/zegar/parametr, konflikt i odmowa Zastosuj, odmowa maszyny, wyłączona maszyna, Cofnij, zmiana z zewnątrz, biblioteka, eksport i import, plik z `..\`, ten sam wynik co `ConfigurationEdits`), `ConfiguratorModuleTests` (moduł w DI z katalogiem i sklepem), `ConfigurationEditsTests` (`SetBoard`, `SetParameter`), `McpServerTests` (`board`, `parameter`, lista akcji).

Czy wszystko z okna jest w MCP (sprawdzone):

| Okno | MCP `machine_configure` |
|---|---|
| wybór kopii | `machineId` (`pc`, `pc-2`) |
| dodaj, wyjmij kartę | `place`, `remove` |
| zworka | `jumper` |
| urządzenie na złączu | `attach`, `detach` |
| RAM, zegar | `board` (nowe) |
| parametr płyty (cpu, bios) | `parameter` (nowe) |
| problemy, wolne gniazda, status | `get` (`issues`, `freeSlots`, `valid`, `resetPending`, `refusal`) |
| Zastosuj, Cofnij | `apply`, `revert` |
| wczytaj preset lub profil, plik | `load` (`presetId`, `filePath`) |
| zapisz, usuń, lista | `save`, `delete`, `list` |

Luki (świadome):

- **Eksport do dowolnego pliku**: okno zapisuje tam, gdzie wskaże użytkownik; MCP zapisuje tylko w katalogu biblioteki (`save`), a JSON konfiguracji można odczytać z `get`. Bez zmiany: MCP nie ma pisać poza biblioteką.
- **Zapisz jako nowy**: okno robi nowy profil, gdy nazwa różni się od nazwy bieżącej konfiguracji (`SaveToLibrary(asNew)`); MCP `save` z `name` zmienia nazwę, ale zostawia id profilu.
- **Pliki BIOS z katalogu `roms/`** jako opcje parametru `bios`: ani okno, ani `get` ich nie wyliczają (opcje statyczne); wybór pliku tylko przez `set`.
- **Podsumowanie przełączników płyty** (`IBoardSwitches`): nie ma go w oknie ani w MCP.
- **Przeciąganie kart** myszą: nie zrobione (dodawanie przyciskiem z palety do wybranego wolnego gniazda). Bez testów wizualnych (brak infrastruktury STA).
- Okno nie odświeża się samo po resecie z zewnątrz (przycisk Odśwież i wejście na stronę); zmiany konfiguracji z MCP widzi od razu.

## T17.13 hdd-folder, etap A (2026-12-04)

Zrobione: folder hosta jako dysk twardy (odczyt; zapis gościa opisany w etapie B poniżej).

- `HostFolderPolicy.Resolve(root, path)` (`Emu.Machines.Pc`): ścieżka względna wobec katalogu obrazów (`ImageLibrary`), bez `..`, `.`, dysku, pustych i zakazanych segmentów Windows; po złożeniu pełna ścieżka musi leżeć w korzeniu, a dowiązania (symlink, junction) kończące poza korzeniem są odrzucane.
- `FolderDiskImage` (`IHardDiskImage`): MBR + FAT16 budowane w pamięci z folderu (nazwy 8.3, `~N` przy kolizji, bez długich nazw, linki nie są śledzone), dane plików czytane z hosta na żądanie. Geometria z tabeli typów BIOS-u AT (`AtFixedDiskTypes.Table`), więc dysk D: AT wpisuje typ w CMOS 12h (`Cmos146818.SetSecondFixedDiskType`). Granice (`ponytail:` w kodzie): treść do ok. 84 MB, najwyżej 2048 wpisów, 512 w katalogu głównym.
- Sesja PC (`PcEmulatorSession.HostFolder.cs`): `hd1` na AT (dysk D:) i `hd0` na XT-IDE (C:). Zgoda `HostFolderConsent` (pole w panelu PC, domyślnie wyłączone, nie zapisywane); bez zgody folder nie jest podłączony. Folder jest rejestrowany w `MediaLocks` (slot `folder:hdN`, `writable: true`, `Claim` przed `Sync`), zagnieżdżone foldery się wykluczają, drugi komputer dostaje `busy`.
- Mapper: `hdd-folder` przestał być luką; luką zostaje brak `path` oraz `hd1` na XT-IDE (jeden napęd). `PcHardwareMapper.HardDiskFolders` zwraca żądania.
- MCP: `app_get_state`/odpowiedź `emulator_control` ma `hostFolder` `{ status, consent, folders }`, tylko do odczytu (`IEmulatorHostFolderStatus`); żadna akcja MCP nie ustawia zgody.
- Preset `generic-pc-386` nadal się nie zbuduje (brak rekordu 386, T16).

## T17.13 hdd-folder, etap B: zapis gościa na host (2026-12-04)

- Gość zapisuje sektory do nakładki w pamięci (`FolderDiskImage.WriteSector`), nigdy bezpośrednio na host. `Flush` odczytuje wolumen FAT16 w stanie, jaki zostawił gość (nakładka na obrazie z hosta), porównuje go z tym, co ma folder, i stosuje różnicę. Obraz ma stały rozmiar (typ z tabeli BIOS-u), więc folder nie urośnie ponad dysk, a pełny dysk jest błędem gościa.
- Nazwy: tylko 8.3 od gościa. Istniejące pliki hosta zachowują długie nazwy (mapowanie krótka nazwa → plik hosta jest stałe, z etapu A). Nazwy z zakazanymi znakami Windows i nazwy urządzeń (`CON`, `NUL`, `COM1`...) są pomijane z błędem.
- Zmieniony plik hosta nie jest nadpisywany: `MediaFileVersion.PathToWrite` daje kopię `.conflict-*` obok, `Wrote` powiadamia użytkownika (ten sam mechanizm co obrazy dysków), nowa ścieżka jest dalej używana.
- Usunięcie przez gościa przenosi plik lub folder do `.deleted` w folderze (nazwa z datą), nigdy kasowanie. Zmiana nazwy przez gościa zmienia nazwę pliku hosta; nowy plik, który tylko zajął numer klastra skasowanego, nie jest uznawany za zmianę nazwy (stara treść trafia do `.deleted`).
- Cel zapisu przechodzi kontrolę po rozwiązaniu pełnych ścieżek: poza folderem, pod dowiązaniem albo dowiązanie jako cel = błąd, nic nie jest zapisywane, zmiany czekają na kolejną próbę. Zapis przez plik tymczasowy `*.wpfapp4.tmp` + `File.Move`.
- Kiedy: tło co ok. 2 s (`PcEmulatorSession.HostFolderFlushSeconds`), ale dopiero gdy gość 500 ms nie pisał (FAT i katalog zapisują się osobno); wymuszone przy wyrzuceniu obrazu, zmianie zgody lub konfiguracji, resecie (przebudowa maszyny) i zamknięciu (`Dispose` obrazu robi `Flush`). Zmiana układu dysku przez gościa (np. format) = błąd, nic nie jest zapisywane.
- Błędy: `[LoggerMessage]` w sesji, a w MCP `hostFolder.lastError` i `hostFolder.conflicts` (tylko do odczytu).
- Granice (`ponytail:` w kodzie): długie nazwy VFAT tworzone przez gościa nie są rozumiane (plik dostaje nazwę 8.3 na hoście); nakładka trzyma wszystkie sektory zapisane przez gościa do końca życia obrazu (najwyżej rozmiar dysku); daty z wpisów gościa nie są kopiowane do plików hosta; nadpisanie pliku przez gościa jest zwykłym zapisem (poprzednia wersja nie trafia do `.deleted`, chroni ją tylko kontrola zmiany na hoście).
- Testy: `HostFolderWriteTests` (m.in. 40 losowych serii operacji gościa: tworzenie, nadpisanie, kasowanie, katalogi, zmiana nazwy; stan folderu zgodny z modelem i nic poza folderem; konflikt; `.deleted`; dowiązania; zamknięcie bez utraty danych).

