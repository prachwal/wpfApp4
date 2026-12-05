# Plan przeprojektowania GUI emulatora PC (`WpfApp4.Modules.Pc`)

> [!NOTE]
> Dokument opisuje diagnozę obecnego interfejsu użytkownika emulatora IBM PC/XT/AT/386, przeniesienie sprawdzonych wzorców ergonomii i UI/UX z poprzedniej generacji (`C:\Users\przem\source\wpf-app`), docelową architekturę nowego GUI (wzorowaną na `WpfApp4.Modules.Configurator` i hybrydowym układzie `Expander` + zakładki), konkretne optymalizacje MVVM/WPF/wydajności oraz 5-etapowy plan wdrożenia wraz z weryfikacją testami xUnit i narzędziami MCP (`wpfapp4-runtime`).

---

## 1. Diagnoza obecnego GUI PC

### 1.1. Struktura obecnego widoku i przeciążenie prawej kolumny
Obecny interfejs modułu `WpfApp4.Modules.Pc` mieści się w zaledwie 101 liniach pliku [PcTemplates.xaml](file:///c:/Users/przem/source/wpfApp4/src/Modules/WpfApp4.Modules.Pc/Resources/PcTemplates.xaml) i jest osadzony wewnątrz współdzielonego widoku [RasterMachineView.xaml](file:///c:/Users/przem/source/wpfApp4/src/WpfApp4.Abstractions/Views/RasterMachineView.xaml) poprzez `Tag="{StaticResource PcSidePanel}"`.

Układ `RasterMachineView.xaml` wymusza:
- **Wiersz 0**: Nagłówek z tytułem (`Title` + `CopySuffix`), telemetrią (`TelemetryText`), komunikatem błędu (`MachineStatusText`) oraz dwurzędowy `WrapPanel` paska transportu i opcji obrazu.
- **Wiersz 1, kolumna 0 (`1.45*`, `MinWidth="460"`)**: `PrintoutTabStrip`, `PrintoutPreview` / `MachineScreenBorder` (`MachineScreenImage`), dolny pasek wpisywania tekstu (`MachineCommandTextBox`, `MachineSendButton`).
- **Wiersz 1, kolumna 2 (`*`, `MinWidth="340"`, `MaxWidth="440"`)**: pojedynczy pionowy `ScrollViewer` zawierający kolejno `MachineDebuggerPanel`, `PrinterCard` oraz cały `PcSidePanel` ułożony jako płaski `StackPanel` kart `FluentCardBorderStyle`:
  1. Karta profilu/BIOS (`RomNoteText`, `PcMachineNoteText`)
  2. Karta stacji dyskietek A: i B: (`PcFloppyAText`, `PcFloppyBText`, przyciski Insert/Eject, `IsFloppyAWritable` / `IsFloppyBWritable`)
  3. Karta dysku twardego / XT-IDE (`PcXtIdeCheckBox`, `PcHardDiskText`, Insert/Eject, `IsHardDiskWritable`, `XtIdeNoteText`, warunkowy blok `ShowsHostFolder`)
  4. Warunkowa karta CD-ROM (`HasCdRom`)
  5. Warunkowa karta sieci NE2000 (`HasNetwork`)
  6. Stopka `Pc_Limitations`

**Skutki ergonomiczne**:
- Wszystkie karty są stłoczone w wąskiej kolumnie `340–440 px`. Przy otwartym debuggerze CPU (`MachineDebuggerPanel`) lub aktywnych urządzeniach (AT/386: dyskietki + HDD + `hdd-folder` + CD-ROM + NE2000) użytkownik musi ciągle przewijać panel w dół i w górę, żeby podejrzeć liczniki sieci, zgodę na folder hosta czy stan dysków.
- Brak kategoryzacji powoduje mieszanie rzadko zmienianej konfiguracji sprzętu (np. przełączanie kart ISA) z częstymi akcjami operacyjnymi (zmiana dyskietki, płyty CD, wysłanie komendy).

### 1.2. Wykryte błędy funkcjonalne i luki w `PcTemplates.xaml`
Analiza [PcTemplates.xaml](file:///c:/Users/przem/source/wpfApp4/src/Modules/WpfApp4.Modules.Pc/Resources/PcTemplates.xaml), [PcViewModel.cs](file:///c:/Users/przem/source/wpfApp4/src/Modules/WpfApp4.Modules.Pc/ViewModels/PcViewModel.cs) oraz [PcEmulatorSession.cs](file:///c:/Users/przem/source/wpfApp4/src/Modules/WpfApp4.Modules.Pc/Services/PcEmulatorSession.cs) ujawniła następujące realne defekty obecnego UI:

1. **Zablokowany dysk twardy C: na PC/AT (`ibm-pc-5170`) i Generic PC 386 (`pc386-vga`)**:
   - W `PcEmulatorSession.cs` właściwość `HasHardDisk` jest zdefiniowana jako `HasXtIde || IsAt` (ponieważ AT i 386 mają wbudowany kontroler WD1003, więc `HasXtIde == false`).
   - Tymczasem w `PcTemplates.xaml` przyciski `PcPickHardDiskButton`, `PcEjectHardDiskButton` oraz checkbox `PcHardDiskWritableCheckBox` są zbindowane do `IsEnabled="{Binding HasXtIde}"` zamiast `HasHardDisk`! W rezultacie w UI na AT i 386 nie da się włożyć ani wysunąć obrazu dysku C: (choć przez MCP `emulator_media` działa poprawnie).
   - Ponadto checkbox `PcXtIdeCheckBox` pozostaje aktywny na AT/386, mimo że `PcExpansions` blokuje przełączanie `hdc` (`NotOnAt` / `Pc_Expansion_HdcBuiltIn`), więc kliknięcie go nie daje żadnego efektu ani komunikatu.
2. **Ukryte błędy i konflikty folderu hosta (`hdd-folder`) oraz nośników z konfiguracji**:
   - `PcViewModel` udostępnia właściwości `HostFolders`, `HostFolderError`, `HostFolderConflicts` (pliki `.conflict-*`) oraz `ConfiguredMediaProblems`, lecz `PcTemplates.xaml` wyświetla wyłącznie `HostFolderConsent` oraz jedną linię `HostFolderStatusText`. Użytkownik nie widzi ścieżek udostępnionych napędów (`hd0` / `hd1`), błędów zapisu ani listy wygenerowanych konfliktów.
3. **Brak wywołania `Serial.Refresh()` w `PcViewModel.OnMachineTick()`**:
   - `PcViewModel` tworzy w konstruktorze `SerialPortViewModel Serial` i obsługuje `COM1` w `PcEmulatorSession.ServeSerialUnsafe()`, ale nigdy nie wywołuje `Serial.Refresh()` w `OnMachineTick()`. Nawet gdyby `SerialPortCard` został dodany do XAML bez poprawki VM, stan linii RS-232, licznik błędów, status modemu i transkrypt nie odświeżałyby się automatycznie.

### 1.3. Funkcje obecne w `PcViewModel`, a całkowicie niewidoczne w XAML
`PcViewModel` (668 linii) implementuje bogaty zestaw kontraktów, z których większość nie ma żadnej reprezentacji w `PcTemplates.xaml`:

| Obszar / Funkcja | Implementacja w `PcViewModel` / `PcEmulatorSession` | Stan w obecnym XAML (`PcTemplates.xaml`) |
|---|---|---|
| **Port szeregowy COM1** | `SerialPortViewModel Serial` (`IEmulatorSerialHost`), obsługa `terminal`, `loopback`, `bbs`, `file`, `modem`, `modem-tcp` + `SerialNetworkConsentCheckBox` | **Brak** (`<views:SerialPortCard>` nie jest osadzony) |
| **Drukarka LPT1 (Epson FX-80)** | `IEmulatorPrinterController`, `IEmulatorPrinterNotifications`, `IEmulatorPrinterFileOutput` (`SetPrinterOutputFile`) | **Brak** (`PcViewModel` nie nadpisuje `PrinterPanel` ani `Printout` z `RasterMachineViewModel`) |
| **Karty rozszerzeń (`PcExpansions`)** | 11 pozycji: `hdc`, `drive-a-write`, `drive-b-write`, `adlib`, `sb`, `parallel-covox`, `game-joystick`, `com1`, `serial-mouse`, `lpt1-printer`, `cassette` | Widoczne tylko `hdc` i flagi zapisu `A:`/`B:` |
| **Konfigurator sprzętowy** | `IEmulatorConfigurationController` (`Catalog`, `Configuration`, `ActiveConfiguration`, `SetConfiguration`, `ConfigurationRefusal`) | **Brak** podglądu slotów, zworek, zasobów hex, konfliktów walidatora i stanu `resetPending` |
| **Magnetofon / Kaseta** | `LoadTape(string)`, `TapeControl(string)`, `HasCassette`, `TapePath` | **Brak** jakichkolwiek kontrolek napędu taśmy |
| **Mysz szeregowa i Joystick** | `IEmulatorPointerInput.SetMouse` (`HasSerialMouse`), `IEmulatorJoystickController` (`HasGameJoystick`, port 1) | **Brak** informacji o aktywnej myszy na COM1 lub porcie gier `201h` |
| **Nagrywanie dźwięku WAV** | `IWavRecordingSession? WavSession => _session` | **Brak** przycisku nagrywania WAV w `RasterMachineView.xaml` (w przeciwieństwie do `MsxView` i `KayproView`) |

### 1.4. Przeciążenie górnego paska w `RasterMachineView.xaml`
Prawa strona nagłówka `RasterMachineView.xaml` zawiera 2 gęste panele `WrapPanel`:
- Wiersz 1: `Power`, `Run/Pause`, `Reset`, `ProfileComboBox` (215 px), `SpeedComboBox` (96 px).
- Wiersz 2 (12 kontrolek obok siebie): `QuickSave`, `QuickLoad`, `SaveState`, `LoadState`, `PNG`, `PhosphorComboBox`, `ScanlinesCheckBox`, `FrameBlendToggle`, 3 suwaki z etykietami (`CrtStrength`, `ColorBleed`, `Saturation`) oraz `DebugToggleButton`.

Na oknach o mniejszej szerokości drugi wiersz zawija się do 3–4 linii, zabierając przestrzeń pionową monitora. Jednocześnie `RasterMachineView.xaml` jest współdzielony przez **8 modułów maszyn** (`Apple1`, `Console6502`, `Cpm`, `Pc`, `Pet`, `Plus4`, `Trs80`, `Vic20`), dlatego jego przebudowa musi zachować kompatybilność wsteczną wszystkich 8 widoków i istniejących `AutomationId`.

### 1.5. Problemy wydajnościowe w pętli odświeżania UI
W `RasterMachineViewModel.OnPresentTick()` metoda `OnMachineTick()` wywoływana jest co 30 klatek (ok. 2 razy/s przy 60 Hz). Obecna implementacja `PcViewModel.OnMachineTick()` (`PcViewModel.cs:553–582`) powoduje zbędną pracę na wątku UI:
- Bezwarunkowo wywołuje `OnPropertyChanged` dla 12 właściwości (`HasCdRom`, `HasNetwork`, `NetworkConsent`, `CanAllowNetwork`, `IsFloppyAWritable`, `IsFloppyBWritable`, `IsHardDiskWritable`, `HasXtIde`, `HostFolderConsent`, `ShowsHostFolder`, `HostFolderStatusText`, `Expansions`), nawet jeśli stan nie uległ zmianie.
- Wywołanie `OnPropertyChanged(nameof(Expansions))` uruchamia getter `_expansions.Expansions`, który przy każdym wywołaniu alokuje nową listę `List<EmulatorExpansion>` i 11 rekordów `EmulatorExpansion`.
- `DescribeNetworkText()` w każdym ticku woła `_session.DescribeNetwork()` (co przy aktywnym SLIRP tworzy nowy słownik przez `ToDictionary(...)` w `PcEmulatorSession.Network.cs:53`) i składa wielowierszowy łańcuch znaków nawet wtedy, gdy liczniki TX/RX nie drgnęły lub karta sieciowa nie jest widoczna na ekranie.

---

## 2. Wzorce UI/UX z poprzedniej generacji (`wpf-app`) i ich adaptacja do `wpfApp4`

Analiza poprzedniej generacji aplikacji w `C:\Users\przem\source\wpf-app` ujawniła kilka bardzo dopracowanych rozwiązań ergonomicznych, które bezpośrednio rozwiązują problemy zdiagnozowane w sekcji 1 — przy zachowaniu nowoczesnej architektury modularnej `wpfApp4` (Fluent Theme, lokalizacja `.resx`, DI, MCP, brak code-behind i zerowe alokacje w pętli emulacji).

### 2.1. Przegląd sprawdzonych wzorców z `wpf-app`

1. **[EmulatorTabView.xaml](file:///C:/Users/przem/source/wpf-app/src/Features/WpfApp.Module.Emulator/EmulatorTabView.xaml) oraz [EmulatorDriveStyles.xaml](file:///C:/Users/przem/source/wpf-app/src/Features/WpfApp.Module.Emulator/EmulatorDriveStyles.xaml)**:
   - **Czysty pasek górny**: selektory maszyny/konfiguracji oraz menu `Konfiguracja ▾` (`OpenConfigurationCommand`, `OpenConfigurationFromFileCommand`) po lewej; po prawej **jedno wspólne miejsce dla pary `Uruchom` ↔ `Zatrzymaj`** (`Grid`, w którym widoczny jest wyłącznie przycisk pasujący do bieżącego stanu), `Reset` oraz rozwijane menu **`Stan ▾`** (`ContextMenu` dla operacji snapshotów) zamiast szeregu osobnych przycisków.
   - **Globalny baner `MessageBanner`** bezpośrednio pod górnym paskiem (`Grid.Row="1"`, `Severity="Danger"`) dla błędów startu, konfiguracji i snapshotów — nie ściska nagłówka i jest natychmiast widoczny ponad całym ekranem maszyny.
   - **Zwijane sekcje `Expander` z plakietkami statusu (`Section.Badge` i `Section.BadgeBrush`)** dla sekcji `MASZYNA`, `SPRZĘT PC`, `PAMIĘĆ I ZEGAR`, `DYSKIETKI`, `DYSK TWARDY`, `MAGNETOFON`: użytkownik widzi skrót stanu w nagłówku nawet po zwinięciu sekcji (np. nazwę nośnika albo bursztynowe wyróżnienie, gdy `HardwareChangePending == true`).
   - **Dwukolumnowy `UniformGrid` dla zatok napędów (`FloppyDriveControl` A:/B:, `HardDriveControl` C:/D:)**: zamiast wysokich, piętrowo ułożonych bloków tekstowych — zwarte kafelki `DriveTile` obok siebie, wyposażone w realistyczną czołówkę napędu ze szczeliną, pasek obecności nośnika (`HasMedia`), dwukolorową **lampkę aktywności `StatusLed`** (`Read` / `Write`), podpowiedź szczegółów, obsługę **Drag & Drop** oraz kompaktowy dolny wiersz `Zapis` + `Wysuń`.
   - **Przesuwalny `GridSplitter`** pomiędzy panelem bocznym a monitorem, pozwalający poszerzyć kolumnę sterowania bez sztywnego limitu.

2. **[PcHardwareSection.xaml](file:///C:/Users/przem/source/wpf-app/src/Features/WpfApp.Module.Emulator/Sections/PcHardwareSection.xaml)**:
   - **Zwięzłe podsumowanie sprzętu (`PcSummary`)**: zamiast rozbudowanego edytora upchniętego w wąski pasek, panel wyświetla przejrzystą kartę przeglądu: `PcSummary.Title`, listę kafelków kart (`Slot`, `Title`, `Details` z zasobami hex w czcionce monospace oraz zagnieżdżoną listę podpiętych urządzeń `Attachments`), wbudowane układy w `WrapPanel` (`Onboard`), podsumowanie przełączników (`Switches`), status gotowości (`Status`) oraz baner ostrzegawczy przy `HardwareChangePending` z bezpośrednim przyciskiem **`Reset teraz`**.
   - **Wyraźny podział**: szybka inspekcja bieżącego sprzętu na ekranie maszyny + głębokie projektowanie kart, zworek i gniazd otwierane przez `Konfiguruj…` w dedykowanym konfiguratorze.

3. **[ConfigurationDesignerView.xaml](file:///C:/Users/przem/source/wpf-app/src/Features/WpfApp.Module.Emulator/ConfigurationDesigner/ConfigurationDesignerView.xaml) oraz [ConfigurationWindow.xaml](file:///C:/Users/przem/source/wpf-app/src/Features/WpfApp.Module.Emulator/ConfigurationDesigner/ConfigurationWindow.xaml)**:
   - **Wizualne kafelki gniazd (`SlotViewModel`) i układów płyty (`PlanarItemViewModel`)**: pokazują `OccupantCode` w monospace, `OccupantCaption`, `ResourceText`, zagnieżdżone złącza `AttachmentPointViewModel`, ikonę konfliktu zasobów **`⚠`** (`HasConflict`) oraz menu kontekstowe (`Ustawienia…`, `Usuń kartę z gniazda`).

### 2.2. Zasady adaptacji wzorców `wpf-app` do standardów `wpfApp4`

Nie kopiujemy kodu `wpf-app` 1:1 — adaptujemy ergonomię i układ, eliminując stare długi techniczne (`ShowDialog()`, per-kafelkowe timery, statyczne zasoby kolorów, brak i18n):

| Wzorzec z `wpf-app` | Jak adoptujemy go w `wpfApp4` | Dostosowanie do zasad `wpfApp4` |
|---|---|---|
| **Pasek górny + `Stan ▾` + single-slot `Start/Stop`** | Konsolidujemy prawą stronę nagłówka [RasterMachineView.xaml](file:///c:/Users/przem/source/wpfApp4/src/WpfApp4.Abstractions/Views/RasterMachineView.xaml): pojedynczy slot akcji głównej (`Power On` gdy wyłączony ↔ `Start/Pauza` + kompaktowe `Wyłącz` gdy włączony), `Reset`, menu **`Stan ▾`** (`QuickSave F5`, `QuickLoad F9`, `Zapisz stan…`, `Wczytaj stan…`), `PNG`, `WAV` i szuflada **`Obraz / CRT ▾`** | Zachowanie kompatybilności wszystkich 8 maszyn współdzielących `RasterMachineView`, zachowanie `KeyBinding F5/F9`, `emulator_control` oraz kluczowych `AutomationId` |
| **Globalny `MessageBanner` pod paskiem** | Osadzenie gotowej kontrolki [InfoBanner.xaml](file:///c:/Users/przem/source/wpfApp4/src/WpfApp4.Abstractions/Controls/InfoBanner.xaml) bezpośrednio pod nagłówkiem (`Grid.Row="1"`) dla błędów uruchomienia/konfiguracji/stanu oraz w panelu PC dla `ResetPending` | Zero duplikacji kontrolek; pełne wsparcie Fluent `{DynamicResource ...}` i zachowanie `MachineStatusText` |
| **Zwijane `Expander`y z `Section.Badge` / `Section.BadgeBrush`** | Właściwość dołączana (`SectionBadgeBehavior` / `SectionExpander` w `WpfApp4.Abstractions`) używana wewnątrz zakładek PC (`SPRZĘT PC`, `DYSKIETKI`, `DYSK TWARDY / CD-ROM`, `FOLDER HOSTA`, `MAGNETOFON`, `SIEĆ NE2000`, `COM1`, `LPT1`) | Pędzle wyłącznie przez `{DynamicResource ...}` (Light/Dark/System) zamiast statycznych zasobów; wszystkie etykiety w `Strings.resx` / `Strings.pl.resx` |
| **2-kolumnowy `UniformGrid` z `DriveTile` i LED `Read`/`Write`** | Nowa lekka kontrolka `DriveTile` w `WpfApp4.Abstractions` dla stacji `A:`/`B:` oraz `C:`/`CD-ROM` (lub `C:`/`D:`) w `UniformGrid Columns="2"` + opcjonalny wariant magnetofonu | Zamiast 50 ms `DispatcherTimer` wewnątrz `DriveTile.cs` i `OpenFileDialog.ShowDialog()`, kafelek odświeża się przez wspólny `OnMachineTick()`, wywołuje **`FileDialogs.Show`**, a przyciski/checkboxy zachowują wszystkie dotychczasowe `Pc*AutomationId` |
| **Karty podsumowania `PcSummary` + kafelki gniazd z `⚠` + `Konfiguruj…`** | W module PC: zwięzły `PcSummary` + szybka edycja inline zworek/kart przez wspólny `MachineConfigurationEditorViewModel` + przycisk **`Konfiguruj…`** (`PcOpenConfiguratorButton`) otwierający `WpfApp4.Modules.Configurator` na bieżącej instancji | Zero referencji projektu `Modules.Pc` → `Modules.Configurator`; źródłem prawdy pozostaje `IEmulatorConfigurationController` i `ConfigurationValidator` |

### 2.3. Wykorzystanie gotowych sygnałów aktywności napędów z rdzenia `wpfApp4`
Ważne uproszczenie: emulacja PC w `wpfApp4` **już posiada** bezalokacyjne śledzenie aktywności napędów typu `DriveActivity` (`Idle`, `Read`, `Write` w [FloppyDrive.cs](file:///c:/Users/przem/source/wpfApp4/src/Emulation/WpfApp4.Emu.Devices.C64/Fdc/FloppyDrive.cs)):
- Kontroler dyskietek [Fdc765.cs](file:///c:/Users/przem/source/wpfApp4/src/Emulation/WpfApp4.Emu.Machines.Pc/Fdc765.cs) udostępnia `GetActivity(int drive)` (uwzględniając zarówno transfer, jak i obroty silnika `_motors`).
- Kontrolery dysków twardych [XtIdeController.cs](file:///c:/Users/przem/source/wpfApp4/src/Emulation/WpfApp4.Emu.Machines.Pc/XtIdeController.cs) i [Wd1003Controller.cs](file:///c:/Users/przem/source/wpfApp4/src/Emulation/WpfApp4.Emu.Machines.Pc/Wd1003Controller.cs) wystawiają `Drive.Activity` (`DriveActivity`).

Wystarczy więc przekazać te wartości z `PcEmulatorSession` do `PcViewModel` w ramach różnicowego `OnMachineTick()` (ewentualnie częściej tylko przy zmianie stanu LED), bez tworzenia osobnych timerów i bez modyfikacji gorącej pętli CPU.

---

## 3. Koncepcja docelowego GUI PC (hybryda `wpf-app` + `WpfApp4.Modules.Configurator`)

### 3.1. Podział ról: ekran PC vs `ConfiguratorView` (bez duplikacji logiki)
Aby uniknąć duplikacji logiki między modułem PC a stroną Konfiguratora (`WpfApp4.Modules.Configurator`):
- **Pełny warsztat konfiguracyjny** pozostaje w [ConfiguratorView.xaml](file:///c:/Users/przem/source/wpfApp4/src/Modules/WpfApp4.Modules.Configurator/Views/ConfiguratorView.xaml): zarządzanie biblioteką profili użytkownika (`ConfigurationStore`), zapis/usuwanie presetów, import/eksport zewnętrznych plików `.json` oraz szeroki 3-kolumnowy widok dla wszystkich maszyn wspierających `IEmulatorConfigurationController`. W kolejnym kroku te same wzorce kafelków slotów z `ConfigurationDesignerView.xaml` (`Slot`, `Code`, `ResourcesText` hex, ikona `⚠`, wbudowane układy `Onboard`) mogą wzbogacić również widok Konfiguratora.
- **Ekran PC (`WpfApp4.Modules.Pc`)** łączy wzorzec czytelnego podsumowania **`PcSummary`** (znany z `PcHardwareSection.xaml`) z kompaktowym **edytorem w miejscu** w prawej kolumnie, korzystającym dokładnie z tej samej warstwy wspólnej (`IEmulatorConfigurationController`, `ConfigurationEdits` w `WpfApp4.Emu.Abstractions` oraz `ConfigurationWorkflow` w `WpfApp4.Abstractions`), oraz przyciskiem **`Konfiguruj…`** przechodzącym jednym kliknięciem do pełnego Konfiguratora dla bieżącej kopii maszyny (`pc`, `pc-2` itd.).
- Moduł `WpfApp4.Modules.Pc` **nie otrzymuje** referencji projektu do `WpfApp4.Modules.Configurator` — wspólne modele podsumowania (`PcHardwareSummary` / `HardwareSummaryCard`) i edytora sprzętu (`MachineConfigurationEditorViewModel`) mieszkają w `WpfApp4.Abstractions`.

### 3.2. Docelowy układ ekranu PC (architektura i szkic układu)

```mermaid
flowchart TD
    Top["Pasek główny RasterMachineView: Power/Start-Stop, Reset, Profil, Prędkość, Stan ▼, PNG, WAV, Obraz/CRT ▼, Debug"]
    Drawer["Opcjonalna szuflada MachineDisplayToolbar (rozwijana przez MachineDisplayOptionsToggle)"]
    Banner["Globalny InfoBanner błędów i statusów (MachineStatusBanner)"]
    Main["Obszar główny (Grid.Row=2) z GridSplitter"]
    Left["Lewa kolumna (1.45*): PrintoutTabStrip + Monitor / Podgląd wydruku + Pasek wpisywania"]
    Right["Prawa kolumna (*, MinWidth 340, MaxWidth 520)"]
    Alerts["Przypięte alerty: Baner ResetPending (Zastosuj / Cofnij) + ConfigurationRefusal"]
    Debug["Opcjonalny MachineDebuggerPanel (przypięty nad zakładkami, gdy ShowDebugger = true)"]
    Tabs["PcSideTabControl (3 zakładki z własnym ScrollViewer wewnątrz każdej zakładki)"]
    T0["Zakładka 0: Napędy i nośniki (Expander SPRZĘT PC + UniformGrid 2-kol. DriveTile + Folder hosta + Kaseta)"]
    T1["Zakładka 1: Sprzęt i karty (PcSummary + Płyta/RAM/Zegar + Sloty z kodem/hex/⚠ + Zworki + Walidator + Konfiguruj…)"]
    T2["Zakładka 2: Porty i I/O (Expander NE2000 + SerialPortCard COM1 + PrinterCard LPT1 + Audio/Joystick/Mysz)"]

    Top --> Drawer --> Banner --> Main
    Main --> Left
    Main --> Right
    Right --> Alerts --> Debug --> Tabs
    Tabs --> T0
    Tabs --> T1
    Tabs --> T2
```

**Szkic docelowego widoku (prawa kolumna w `Napędy i nośniki` oraz odchudzony nagłówek)**:

```text
+---------------------------------------------------------------------------------------------------+
| IBM PC / XT  [4.77 MHz • 60.0 FPS (100%) • 12.4M cyc]   [Start/Pauza][Wyłącz][Reset][Profil▾][100%▾]|
|                                                         [Stan ▾][PNG][● WAV][Obraz/CRT ▾][Debug]   |
+---------------------------------------------------------------------------------------------------+
| [Opcjonalna szuflada Obraz/CRT ▾: Fosfor▾ | Scanlines | FrameBlend | CRT / Bleed / Sat + Reset]  |
| [Globalny InfoBanner (ukryty, gdy brak błędu startu / snapshotu / odmowy konfiguracji)]          |
+---------------------------------------------------+--+--------------------------------------------+
| [Monitor] [Wydruk]                                |  | [InfoBanner: Zmiana sprzętu -> Reset teraz]|
| +-----------------------------------------------+ |  | [Napędy i nośniki] [Sprzęt i karty] [Porty]|
| |                                               | |  | ------------------------------------------ |
| |              Ekran CGA/EGA/VGA                | |< | ▸ SPRZĘT PC        [5170 · 640K · WD1003]  |
| |                                               | |  | ▾ DYSKIETKI               [DOS 6.22 | —]   |
| +-----------------------------------------------+ |  | +-------------------+ +------------------+ |
| [Polecenie:] [_______________________] [Wyślij]   |  | | A:         (●)LED | | B:        (○)LED | |
|                                                   |  | | [======------]    | | [------]         | |
|                                                   |  | | dos622.img        | | Brak dysku       | |
|                                                   |  | | [x] Zapis [Wysuń] | | [ ] Zapis [Wysuń]| |
|                                                   |  | +-------------------+ +------------------+ |
|                                                   |  | ▾ DYSK TWARDY I CD-ROM       [WD1003 | C:] |
|                                                   |  | +-------------------+ +------------------+ |
|                                                   |  | | C: HDD     (●)LED | | CD-ROM    (○)LED | |
|                                                   |  | | [======------]    | | [------]         | |
|                                                   |  | | freedos.img       | | Brak płyty       | |
|                                                   |  | | [x] Zapis [Wysuń] | | [Włóż]  [Wysuń]  | |
|                                                   |  | +-------------------+ +------------------+ |
|                                                   |  | ▸ FOLDER HOSTA            [2 foldery / OK] |
|                                                   |  | ▸ MAGNETOFON              [Brak kasety]    |
+---------------------------------------------------+--+--------------------------------------------+
```

#### Przypięta strefa nad zakładkami (zawsze widoczna, gdy dotyczy)
1. **Baner oczekujących zmian sprzętowych (`ResetPending == true`)**:
   - Wykorzystuje [InfoBanner.xaml](file:///c:/Users/przem/source/wpfApp4/src/WpfApp4.Abstractions/Controls/InfoBanner.xaml) z `Severity="Warning"`, pokazujący komunikat o niezastosowanych zmianach względem `ActiveConfiguration`.
   - Przyciski akcji: **`Zastosuj (Reset)`** (`PcApplyConfigButton`, wywołuje `ConfigurationWorkflow.Apply`, jak przycisk `Reset teraz` w `PcHardwareSection.xaml`) oraz **`Cofnij`** (`PcRevertConfigButton`, wywołuje `ConfigurationWorkflow.Revert`).
   - Daje to użytkownikowi korzyść znaną z `ConfiguratorView`: można włożyć kilka kart, ustawić zworki i złącza, a następnie wykonać **jeden** kontrolowany reset maszyny.
2. **Baner odmowy startu / zatrzymania CPU (`MachineNoteText` / `ConfigurationRefusal`)**:
   - Wyświetla brak BIOS-u (`RomMissing`), brak VGA BIOS, zatrzymanie CPU (`Pc_Halted`) lub zlokalizowane braki/błędy z `DescribeRefusal()`.
3. **Debugger CPU (`MachineDebuggerPanel`)**:
   - Pozostaje w `RasterMachineView` nad panelem maszynowym, dzięki czemu włączenie debuggera lub trafienie w breakpoint natychmiast pokazuje rejestry i zrzut RAM bez konieczności zmiany aktywnej zakładki.

### 3.3. Szczegółowy układ 3 zakładek (hybryda `Expander` + `DriveTile` + `PcSummary`)

#### Zakładka 0 (domyślna): `Napędy i nośniki` (`PcTabMedia`)
Zoptymalizowana pod szybkie operacje na mediach podczas pracy w DOS/BIOS, bez przewijania długich kart:
- **Zwinięty domyślnie `Expander` `SPRZĘT PC` (`PcSummaryExpander`)**:
  - Nagłówek z plakietką `Section.Badge` pokazującą aktywną maszynę, RAM i kontroler (np. `5170 · 640 KB · WD1003` lub plakietkę ostrzegawczą `Section.BadgeBrush` przy `ResetPending`), a po rozwinięciu zwięzłe podsumowanie `PcSummary` + szybki przycisk **`Konfiguruj…`**. Pozwala jednym rzutem oka sprawdzić sprzęt bez przełączania zakładki.
- **`Expander` `DYSKIETKI` (domyślnie rozwinięty, `Section.Badge` z nazwami obrazów A:/B:)**:
  - `<UniformGrid Columns="2">` z dwoma kafelkami **`DriveTile`** dla stacji **`A:`** i **`B:`** (wzór `FloppyDriveControl.xaml`):
    - klikalna czołówka z obsługą **Drag & Drop** (wybór pliku wyłącznie przez `FileDialogs.Show`) oraz jawny mały przycisk/akcja dla zachowania `PcInsertFloppyAButton` / `PcInsertFloppyBButton`,
    - dwustanowa **lampka LED (`DriveActivity`)**: `Idle` / `Read` / `Write` pobierana z `Fdc765.GetActivity(drive)`,
    - pasek obecności nośnika (`HasMedia`), krótka nazwa obrazu (`PcFloppyAText`, `PcFloppyBText`), checkbox `Zapis` (`PcFloppyAWritableCheckBox`, `PcFloppyBWritableCheckBox`) i przycisk `Wysuń` (`PcEjectFloppyAButton`, `PcEjectFloppyBButton`).
- **`Expander` `DYSK TWARDY I NAPĘDY MASOWE` (domyślnie rozwinięty, `Section.Badge` z aktywnym kontrolerem)**:
  - **Naprawiony warunek aktywności dysku C:**: `IsEnabled="{Binding HasHardDisk}"` (działa na XT z XT-IDE oraz na AT/386 z wbudowanym WD1003!).
  - `<UniformGrid Columns="2">` zestawiający obok siebie **Dysk twardy C:** (ciemna czołówka wzorowana na `HardDriveControl.xaml` z LED z `XtIdeController.Drive.Activity` / `Wd1003Controller.Activity`, zachowane `PcHardDiskText`, `PcPickHardDiskButton`, `PcEjectHardDiskButton`, `PcHardDiskWritableCheckBox`) oraz sąsiedni kafelek:
    - **CD-ROM** (`HasCdRom == true`, Generic PC 386): z zachowanymi `PcCdRomText`, `PcPickCdRomButton`, `PcEjectCdRomButton`, geometrią z `CdRom.Description` i wskaźnikiem blokady tacki (`CdRom.RemovalPrevented`), **lub**
    - drugi dysk twardy **D:** (gdy konfiguracja posiada `hd1`, lub zwarta etykieta trybu kontrolera).
  - Na płytach XT (gdy `CanToggleXtIde == true`, czyli `!IsAt`) pod kafelkami znajduje się przełącznik `PcXtIdeCheckBox` z informacją o wymaganiu resetu lub komunikatem o braku ROM-u XT-IDE (`XtIdeNoteText`). Na AT/386 przełącznik ten jest zablokowany/ukryty z czytelnym opisem kontrolera wbudowanego (`WD1003 (wbudowany)`).
- **`Expander` `FOLDER HOSTA (hdd-folder)` (widoczny gdy `ShowsHostFolder == true`, `Section.Badge` ze statusem i liczbą konfliktów)**:
  - Domyślnie każdy preset AT ma `hd1` = `hdd-folder` ze ścieżką `<presetId>/shared` (względną do katalogu obrazów); folder powstaje dopiero po zgodzie użytkownika. Przyciski `PcHostFolderChooseButton` (wybór istniejącego folderu, tylko w katalogu obrazów) i `PcHostFolderNewButton` (nowy folder o podanej nazwie) zapisują `path` w konfiguracji; z MCP: `machine_configure` `attach` (`hdd-folder`, `settings.path`). Zgody nie da się ustawić z MCP.
  - `PcHostFolderConsentCheckBox` (zawsze kontrolowany ręcznie przez użytkownika), `PcHostFolderStatusText`.
  - Lista zmapowanych napędów (`hd0` = `C:`, `hd1` = `D:`) ze ścieżkami względnymi/nazwami folderów z `HostFolders`.
  - Ostrzeżenie o błędzie zapisu (`HostFolderError`) oraz zliczenie/lista plików konfliktowych `.conflict-*` (`HostFolderConflicts`).
- **`Expander` `MAGNETOFON` (widoczny gdy `HasCassette == true`, `Section.Badge` z nazwą kasety i trybem)**:
  - Kafelek kasety inspirowany `CassetteDeckControl.xaml` (czytelna nazwa pliku `.cas`/`.tap`, ikona/wskaźnik trybu odtwarzania/nagrywania, przyciski `Włóż`, `Play`, `Stop`, `Przewiń`, `Nagraj`, `Wysuń` podpięte pod `LoadTape` i `TapeControl`).
- **Ostrzeżenie `ConfiguredMediaProblems`**:
  - Kompaktowy `InfoBanner` ostrzegawczy wyświetlany tylko wtedy, gdy obraz zadeklarowany w konfiguracji nie mógł zostać zamontowany (np. brak pliku lub blokada `MediaLocks`).

#### Zakładka 1: `Sprzęt i karty` (`PcTabHardware`) — hybryda `PcHardwareSection` + `ConfiguratorView`
Łączy przejrzyste podsumowanie sprzętu znane z `PcHardwareSection.xaml` z kompaktową edycją w miejscu oraz pełnym wyjściem do Konfiguratora:
1. **Nagłówek przeglądu `PcSummary` + przycisk `Konfiguruj…`**:
   - Nazwa płyty (`BoardName`), aktywny BIOS (`RomNoteText`), wbudowane układy (`Onboard` w `WrapPanel`), podsumowanie przełączników/zworek i gotowości startu.
   - Wyraźny przycisk **`Konfiguruj…`** (`PcOpenConfiguratorButton`) przenoszący do zakładki Konfigurator (`WpfApp4.Modules.Configurator`) z automatycznie wybraną bieżącą kopią maszyny (`pc`, `pc-2` itd.).
2. **`Expander` `PŁYTA GŁÓWNA I PAMIĘĆ` (`Section.Badge`: RAM i zegar)**:
   - `ComboBox`-y dla **RAM (KB)**, **Zegara (Hz)** i parametrów z `BoardSpec.ParameterList` (np. CPU, BIOS, tryb dokładnego taktowania) — wywołujące `ConfigurationEdits.SetBoard` i `ConfigurationEdits.SetParameter`.
3. **`Expander` `GNIAZDA ROZSZERZEŃ I KARTY` (`Section.Badge`: zajęte/wolne sloty oraz znacznik konfliktów)**:
   - Lista gniazd (`Slot 1..N` + `Wbudowane`) stylizowana na kafelki z `ConfigurationDesignerView.xaml` i `PcHardwareSection.xaml`: kod/nazwa karty (`CardName`), skrót zasobów hex w czcionce monospace (`IO: 0x220-0x22F; IRQ: 7; DMA: 1`), zagnieżdżone podpięte urządzenia (`Connectors`/`Attachments`), wskaźnik konfliktu **`⚠`** oraz przycisk `Usuń` (`CanRemove`).
   - Przycisk **`+ Dodaj kartę...`** rozwijający kompaktową listę dostępnych kart (`CompatibleWith(BoardKey)` z wyłączeniem `PlanarList`) z opisem i powodem blokady (np. konflikt `AdLib` ↔ `Sound Blaster 2.0` lub brak wolnego slotu).
   - Sekcja **Szczegóły wybranej karty / slotu**: opis karty, dynamiczna lista `Jumpers` (`ComboBox`-y zmieniające port/IRQ/DMA/ROM przez `ConfigurationEdits.SetJumper`) oraz `Connectors` (`ComboBox`-y podpinające `hdd-folder`, `cdrom-image`, `serial-mouse`, backend `net-hub`/`net-slirp` przez `ConfigurationEdits.Attach`/`Detach`).
4. **`Expander` `WALIDATOR KONFIGURACJI` (`Section.Badge`: `OK` / `Błędy: N`)**:
   - Status z `ConfigurationValidator` (`Konfiguracja poprawna` vs `Błędy: N`) oraz lista komunikatów (`ConfigIssueItem`) w języku użytkownika (`ConfigurationWorkflow.IssueMessage`), wskazująca konflikty zasobów zanim użytkownik kliknie `Zastosuj`.

#### Zakładka 2: `Porty i I/O` (`PcTabPorts`)
Grupuje wszystkie interfejsy zewnętrzne, komunikację i multimedia w czytelnych sekcjach `Expander` z plakietkami stanu:
1. **`Expander` `SIEĆ NE2000` (`HasNetwork == true`, `Section.Badge`: backend + stan zgody)**:
   - Przeniesiona z końca długiego scrolla do stałego miejsca w zakładce `Porty i I/O`.
   - Rozbity, czytelny widok: Port/IRQ/MAC, aktywny backend (`net-none`) vs żądany (`net-hub` / `net-slirp`), liczniki `TX/RX` i `Dropped`, statystyki SLIRP (`Host`: otwarte TCP/UDP, bajty wysłane/odebrane, odmowy `HostNetworkGate`), oraz checkbox **`PcNetworkConsentCheckBox`** (`IsEnabled="{Binding CanAllowNetwork}"`).
   - *Wskazówka UX*: gdy `NetworkConsent == true` lub `Serial.NetworkConsentAllowed == true`, w nagłówku zakładki `Porty i I/O` warto wyświetlać subtelną plakietkę/ikonę aktywnego połączenia sieciowego.
2. **`Expander` `PORT SZEREGOWY COM1` (`HasCom1 == true`, `Section.Badge`: urządzenie/mysz)**:
   - Osadzona współdzielona kontrolka [SerialPortCard.xaml](file:///c:/Users/przem/source/wpfApp4/src/WpfApp4.Abstractions/Views/SerialPortCard.xaml) z `ReturnFocusBehavior.TargetAutomationId="MachineScreenBorder"`.
   - Czytelny `InfoBanner` / notka pomocnicza, gdy do COM1 przypięta jest mysz szeregowa (`HasSerialMouse == true`), ponieważ wtedy kabel RS-232 jest zastąpiony przez `MicrosoftSerialMouse`.
3. **`Expander` `DRUKARKA LPT1` (`HasLptPrinter == true`, `Section.Badge`: profil + liczba bajtów / plik)**:
   - Po włączeniu w `PcViewModel` właściwości `PrinterPanel` (przez dedykowane `PcPrinterPanel`, zob. sekcja 3.4) i `Printout`, `PrinterCard` (profil `fx80`, liczba odebranych bajtów, Zapisz PNG, Nowa strona) wyświetla się w tej zakładce, a nad monitorem pojawia się `PrintoutTabStrip` (`Monitor` / `Wydruk`).
   - Dodatkowo blok wyboru pliku wyjściowego drukarki (wzorowany na [KayproView.xaml](file:///c:/Users/przem/source/wpfApp4/src/Modules/WpfApp4.Modules.Kaypro/Views/KayproView.xaml): `ChoosePrinterFileCommand` / `DetachPrinterFileCommand` podpięte do `SetPrinterOutputFile`), którego brakowało w UI mimo obsługi w `PcViewModel`.
4. **`Expander` `DŹWIĘK I KONTROLERY` (`Section.Badge`: podsumowanie audio/wejścia)**:
   - Zwarty panel podsumowania aktywnych urządzeń I/O (karta FM/DSP: AdLib / Sound Blaster, Covox, port gier `201h` dla joysticka, mysz szeregowa COM1 lub PS/2 IRQ 12) z linkiem „Zmień w Sprzęt i karty”, bez duplikowania przełączników z zakładki 1.

### 3.4. Uporządkowanie górnego paska i układu w `RasterMachineView.xaml` (bez psucia innych 7 maszyn)
Ponieważ [RasterMachineView.xaml](file:///c:/Users/przem/source/wpfApp4/src/WpfApp4.Abstractions/Views/RasterMachineView.xaml) obsługuje także `Apple1`, `Console6502`, `Cpm`, `Pet`, `Plus4`, `Trs80` i `Vic20`:

1. **Odchudzony pasek główny (1 linia) + menu `Stan ▾` + szuflada `Obraz / CRT ▾` (wzorzec `EmulatorTabView.xaml`)**:
   - **Zwarty transport główny (`Power` / `Start↔Pauza`)**:
     - Wzorzec jednego slotu akcji z `EmulatorTabView.xaml` adaptujemy do semantyki `wpfApp4` (gdzie maszyna ma stan Wyłączona / Wstrzymana / Uruchomiona): gdy `!IsPoweredOn`, główną akcją jest przycisk `MachinePowerButton` (`Włącz`); po włączeniu zasilania w głównym slocie widoczny jest `MachineRunPauseButton` (`Start` ↔ `Pauza`), a kompaktowy przycisk `Wyłącz` (`MachinePowerButton` w trybie ikony/mniejszym wariancie lub obok) oraz `MachineResetButton` są od razu dostępne. Wszystkie trzy `AutomationId` (`MachinePowerButton`, `MachineRunPauseButton`, `MachineResetButton`) pozostają w drzewie wizualnym dla zgodności z MCP!
   - **Selektory**: `MachineProfileComboBox`, `MachineSpeedComboBox`.
   - **Przycisk menu `Stan ▾` (`MachineStateMenuButton`)**:
     - Konsoliduje w jednym rozwijanym `ContextMenu` cztery operacje stanu: **`Szybki zapis (F5)`**, **`Szybki odczyt (F9)`**, **`Zapisz stan…`** oraz **`Wczytaj stan…`**.
     - **Ważna uwaga dot. kompatybilności `AutomationId` i skrótów**: `KeyBinding Key="F5"` (`QuickSaveCommand`) i `Key="F9"` (`QuickLoadCommand`) pozostają aktywne na poziomie `UserControl.InputBindings`, a narzędzie MCP `emulator_control` (`quicksave`, `quickload`, `save_state`, `load_state`) działa bezpośrednio przez `IEmulatorStateController`. Ponieważ elementy wewnątrz zamkniętego `ContextMenu` nie istnieją w drzewie wizualnym `ui_inspect_tree`, jeśli istniejące testy UI dla pozostałych 7 maszyn klikają bezpośrednio `MachineQuickSaveButton` / `MachineQuickLoadButton` (albo `MachineSaveStateButton` / `MachineLoadStateButton`), należy albo weryfikować je w testach przed scaleniem i przenieść ewentualne testy UI na `MachineStateMenuButton` / `KeyBinding`, albo zachować małe przyciski `F5` / `F9` w głównym pasku i przenieść do `Stan ▾` jedynie operacje plikowe (`SaveState` / `LoadState`).
   - **Zrzut i dźwięk**: `MachineScreenshotButton` (`PNG`) oraz opcjonalny **`MachineWavRecButton`** (`● WAV` / `■ Stop WAV`), widoczny tylko gdy `HasWavRecording == true` (`WavSession is not null`) — wyrównuje to funkcję PC względem `MsxView` i `KayproView`.
   - **Przełącznik szuflady `Obraz / CRT ▾` (`MachineDisplayOptionsToggle`)** oraz **`MachineDebugToggleButton`** (dostępny 1 kliknięciem w głównej linii).
   - **Wysuwana szuflada `MachineDisplayToolbar` (widoczna gdy `IsDisplayToolbarExpanded == true`)**:
     - `MachinePhosphorComboBox`, `MachineScanlinesCheckBox`, `MachineFrameBlendToggle`, `MachineCrtStrengthSlider`, `MachineColorBleedSlider`, `MachineSaturationSlider` + opcjonalny przycisk `Reset CRT` (`0 / 0 / 100`).
   - **Globalny baner `InfoBanner` (`Grid.Row="1"` pod nagłówkiem)**:
     - Przejmuje rolę `MessageBanner` z `EmulatorTabView.xaml`: prezentuje krytyczne komunikaty błędu/odmowy z wyraźną ramką `Error`/`Warning` i zwalnia kolumnę 0 nagłówka (z zachowaniem `AutomationId="MachineStatusText"` dla tekstu komunikatu).
   - **Zysk**: redukcja przepełnienia górnego paska z ~17 widocznych kontrolek do jednej zwartej linii (~35–60 px oszczędności wysokości na ekranie dla wszystkich 8 maszyn) bez łamania `WrapPanel`.
2. **Obsługa przewijania, `GridSplitter` i szerokości prawego panelu**:
   - W `RasterMachineView.xaml` zewnętrzny `ScrollViewer` w `Grid.Column="2"` uniemożliwiałby przypięcie banera `resetPending` oraz nagłówków `TabControl` podczas przewijania listy slotów lub nośników.
   - **Rozwiązanie**: dodać w `RasterMachineViewModel` właściwość `public virtual bool UseRightPanelScrollViewer => true;` (dla 7 maszyn pozostaje `true`, dla `PcViewModel` zwraca `false`). Dla PC odpowiedzialność za `ScrollViewer` przechodzi do wnętrza każdej z zakładek `PcSidePanel`. Dodatkowo kolumnę `Grid.Column="1"` warto wyposażyć w lekki `GridSplitter` (wzorzec `EmulatorTabView.xaml`) przy `RightPanelMaxWidth` (`440` domyślnie, `520` w `PcViewModel`), dając użytkownikowi swobodę poszerzenia panelu kart i terminala COM1.
3. **Przeniesienie `PrinterCard` dla PC**:
   - W `RasterMachineView.xaml` `PrinterCard` siedzi na stałe nad `ContentControl`. Dla PC, żeby nie wypchnąć zakładek w dół ani nie pokazywać karty drukarki nad `TabControl`, `PcViewModel` wystawia osobną właściwość `PcPrinterPanel` renderowaną wewnątrz `Expander`-a w zakładce `Porty i I/O`, podczas gdy `PrinterPanel` dla zewnętrznego slotu pozostaje `null`, **zachowując `Printout` dla `PrintoutTabStrip` nad monitorem**. To bardzo czyste rozwiązanie niewymagające rozbijania innych maszyn.

### 3.5. Spójna integracja z `WpfApp4.Modules.Configurator`
1. **Współdzielona warstwa prezentacji konfiguracji w `WpfApp4.Abstractions`**:
   - Wzorce z [ConfiguratorItems.cs](file:///c:/Users/przem/source/wpfApp4/src/Modules/WpfApp4.Modules.Configurator/ViewModels/ConfiguratorItems.cs) (`ConfigChoice`, `ConfigJumperViewModel`, `ConfigParameterViewModel`, `ConfigConnectorViewModel`, `ConfigSlotRowViewModel`, `ConfigPaletteItem`, `ConfigIssueItem`) oraz logika formatowania zasobów (`ResourcesText`, `SlotText`, `ReasonText`, budowa `Rows`/`Palette`/`Issues` z `ConfigurationCatalog` i `ConfigurationValidator`) są dziś prywatne w `WpfApp4.Modules.Configurator`.
   - Wydzielenie ich do współdzielonej klasy pomocniczej/komponentu `MachineConfigurationEditorViewModel` (plus lekkich modeli podsumowania `PcHardwareSummary` / `HardwareSummaryCard`) w `WpfApp4.Abstractions` sprawi, że **zarówno `ConfiguratorViewModel`, jak i `PcViewModel`** będą korzystać z jednego kodu budującego listę slotów, zworek, złączy, zasobów hex, znacznika konfliktu `HasConflict` i błędów walidatora.
2. **Przejście z PC do Konfiguratora z preselekcją instancji**:
   - Obecnie [ConfiguratorModule.cs](file:///c:/Users/przem/source/wpfApp4/src/Modules/WpfApp4.Modules.Configurator/ConfiguratorModule.cs) nawiguje do [HomeViewModel.cs](file:///c:/Users/przem/source/wpfApp4/src/Modules/WpfApp4.Modules.Home/ViewModels/HomeViewModel.cs) z parametrem `"configurator"`, a `ConfiguratorViewModel` wybiera domyślnie `list[0]`.
   - Jeśli w `HomeViewModel.OnNavigatedTo(object? parameter)` oprócz `string` obsłużymy rekord nawigacji `HomeTabNavigationRequest(string TabId, object? TabParameter)` (w `WpfApp4.Abstractions`), a `ConfiguratorViewModel` przyjmie `SelectedMachineKey`, to kliknięcie **`Konfiguruj…`** (`PcOpenConfiguratorButton`) z okna `pc-2` otworzy Konfigurator od razu na maszynie `pc-2`.

---

## 4. Propozycje optymalizacji i wymagania kompatybilności

### 4.1. Optymalizacje MVVM i redukcja alokacji w `PcViewModel.OnMachineTick()`
`OnMachineTick()` wywoływany jest przez `DispatcherTimer` co ~0,5 s (co 30 klatek). Należy wyeliminować zbędne odświeżenia i alokacje — oraz **nie powielać** dodatkowych 50 ms timerów per kafelek z `wpf-app/DriveTile.cs`:

1. **Snapshot różnicowy zamiast bezwarunkowego `OnPropertyChanged`**:
   - Zamiast 12 ręcznych wywołań `OnPropertyChanged(...)` w `OnMachineTick()`, utrzymywać prywatny stan poprzedniego odświeżenia lub użyć właściwości z `[ObservableProperty]` (gdzie `SetProperty` sprawdza równość przed wysłaniem zdarzenia). Gdy nic się nie zmieniło, `OnMachineTick()` kończy pracę z **0 powiadomień `PropertyChanged`**.
2. **Bezpośrednie i tanie odświeżanie wskaźników `DriveActivity` (LED napędów)**:
   - Stany `DriveActivity` (`Idle` / `Read` / `Write`) z `Fdc765.GetActivity(0..1)` oraz `XtIdeController` / `Wd1003Controller` są prostym `enum`-em wyliczanym z pól `Volatile.Read` bez alokacji. `PcViewModel` porównuje bieżący stan każdej diody i aktualizuje właściwość kafelka tylko przy zmianie (`Idle ↔ Read ↔ Write`), co daje żywą lampkę przy zerowych alokacjach. *(Opcjonalnie, jeśli animacja LED wymaga krótszego czasu wygaszania niż 0,5 s, pojedynczy lekki hook w `OnPresentTick()` co 3–6 klatek może sprawdzać wyłącznie zmianę 3 wartości `DriveActivity` bez dotykania reszty `OnMachineTick()`.)*
3. **Leniwe odświeżanie zakładek nieaktywnych**:
   - `NetworkText` (oraz zapytanie `_session.DescribeNetwork()`, które w obecności SLIRP alokuje słownik `DeniedByReason`) powinno być wyliczane **tylko wtedy, gdy aktywna jest zakładka `Porty i I/O` (`ActiveSideTabIndex == 2`)** oraz zmienił się co najmniej jeden licznik lub stan zgody/połączenia. Przy przełączeniu użytkownika na zakładkę 2 wywołujemy natychmiastowe odświeżenie `RefreshPortsTab()`.
   - Analogicznie `Serial.Refresh()` wywołujemy w `OnMachineTick()` **tylko wtedy, gdy `HasCom1 && !HasSerialMouse`** (najlepiej gdy aktywna jest zakładka `Porty i I/O` lub podłączone jest urządzenie zewnętrzne wymagające odświeżania statusu, a dodatkowo natychmiast przy wejściu na zakładkę). Kontrakty MCP (`IEmulatorSerialController`) czytają bezpośrednio z `SerialLink`, więc nie tracą aktualności.
   - `HostFolders` / `HostFolderConflicts` / `HostFolderError`: przeliczać tylko przy `ShowsHostFolder == true` (gdy aktywna jest zakładka `Napędy i nośniki` lub zmienił się stan `HostFolderStatus` / liczba błędów / liczba konfliktów).
4. **Brak przebudowy `Expansions` na timerze**:
   - Kolekcja `Expansions` (`IEmulatorExpansionController`) nie zmienia się podczas zwykłych klatek CPU. Należy ją przebudować/cache'ować wyłącznie w reakcji na `ConfigurationChanged`, zmianę zapisywalności dyskietek (`SetFloppyWritable`) i `LanguageChanged`.

### 4.2. Optymalizacje inspektora konfiguracji (`ResetPending` i `Rebuild`)
W `ConfiguratorViewModel.RebuildCore()` (`ConfiguratorViewModel.cs:629–665`) występują dwie kosztowne operacje przy każdym przebudowaniu:
1. **`ResetPending` przez porównanie JSON-ów**: `ConfigurationFile.Serialize(active) != ConfigurationFile.Serialize(configuration)` alokuje dwa pełne stringi JSON.
   - **Optymalizacja**: w `PcEmulatorSession` / `MachineConfiguration` sprawdzać najpierw `ReferenceEquals(active, configuration)` (wspólny przypadek po resecie/starcie, koszt `O(1)` bez alokacji), a dopiero gdy referencje są różne — porównywać strukturalnie lub utrzymywać wersję/hash konfiguracji (`long _configVersion` vs `_activeConfigVersion`).
2. **Paleta kart (`CompatibleWith`)**: próbne wywołanie `ConfigurationEdits.Place(catalog, configuration, card.Id)` dla wszystkich kart w katalogu wykonywać **wyłącznie** po zdarzeniu zmiany konfiguracji (lub przy otwarciu rozwijanej sekcji dodawania kart w zakładce `Sprzęt i karty`), a nigdy w pętli timerów.

### 4.3. Optymalizacje drzewa wizualnego WPF i stylu Fluent
- **Wirtualizacja zawartości nieaktywnych zakładek**: standardowy WPF `TabControl` montuje w drzewie wizualnym wyłącznie zawartość aktywnej zakładki (`TabItem`). Zmniejsza to liczbę aktywnych bindingów, konwerterów i stylów o ponad połowę względem jednego dużego `StackPanel` z 6 kartami.
- **Zwijane `Expander`y i `MachineDisplayToolbar`**: ukryty pasek `MachineDisplayToolbar` (`Visibility.Collapsed`) oraz zwinięte sekcje `Expander` nie uczestniczą w przebiegach `Measure`/`Arrange` podczas zmian tekstu w nagłówku (np. co 0,5 s przy aktualizacji `TelemetryText`).
- **Brak `ShowDialog()`, zamrożone pędzle i czyste `DataTrigger`-y**: w przeciwieństwie do `wpf-app`, w `wpfApp4` wszelkie wskaźniki LED napędów i badge sekcji opieramy o proste style z `DataTrigger` i `{DynamicResource ...}` (pełna obsługa Light/Dark/System bez alokacji w pętli klatek), a wybór plików w `DriveTile` musi przechodzić przez `FileDialogs.Show`.

### 4.4. Zgodność z `PcProfileMediaStore`, `MediaLocks`, zgodami i MCP

1. **`PcProfileMediaStore` (`pc-profile-media.json`)**:
   - Przechowuje ostatnio zamontowany dysk C: (`HardDiskPath`, `Writable`) dla `SelectedProfileId`.
   - W `PcViewModel.OnSessionConfigurationChanged()` przywracanie dysku (`RestoreSavedHardDisk()`) zachodzi tylko wtedy, gdy zmienił się `_session.SelectedProfileId`. Należy pilnować, aby edycja parametrów płyty/kart lub kliknięcie `Zastosuj` w zakładce `Sprzęt i karty` nie zmieniało `_profileId` ani nie nadpisywało ręcznie wybranego dysku C:.
   - W UI dysku C: warto czytelnie pokazać sytuację, gdy konfiguracja używa `hdd-folder` na `hd0` (wtedy obraz `.img` na C: i folder hosta na `hd0` wzajemnie się wykluczają zgodnie z `PcEmulatorSession.HostFolder.cs:163`).
2. **`MediaLocks`, `MediaFileVersion` i `FileDialogs.Show`**:
   - Nowe kontrolki (`DriveTile`, Drag & Drop plików na czołówkę napędu, kontrolki kasety oraz poprawione przyciski HDD dla AT/386) muszą wywoływać wyłącznie istniejące metody `PcViewModel` / `PcEmulatorSession`, które pod spodem rejestrują blokady pod `MediaLocks.Sync` i obsługują `MediaInUseException`.
   - Okna dialogowe w `DriveTile` muszą być uruchamiane **wyłącznie przez `FileDialogs.Show(...)`** (wymóg testowy repozytorium — nigdy bezpośrednio `ShowDialog()` jak w starszym `wpf-app/DriveTile.cs`).
3. **Nienaruszalność zgód bezpieczeństwa**:
   - Trzy zgody: `HostFolderConsent` (`PcHostFolderConsentCheckBox`), `NetworkConsent` (`PcNetworkConsentCheckBox`) oraz `Serial.NetworkConsentAllowed` (`SerialNetworkConsentCheckBox`) **muszą pozostać wyłącznie ręcznymi checkboxami w UI**, domyślnie odznaczonymi przy starcie/przebudowie, bez utrwalania między sesjami i bez możliwości zmiany przez MCP.
4. **Kompatybilność z `wpfapp4-runtime` MCP (`WpfUiAutomationBridge.cs`)**:
   - **Zachowanie istniejących `AutomationProperties.AutomationId`**:
     - W `RasterMachineView.xaml`: `MachineStatusText`, `MachinePowerButton`, `MachineRunPauseButton`, `MachineResetButton`, `MachineProfileComboBox`, `MachineSpeedComboBox`, `MachineScreenshotButton`, `MachinePhosphorComboBox`, `MachineScanlinesCheckBox`, `MachineFrameBlendToggle`, `MachineCrtStrengthSlider`, `MachineColorBleedSlider`, `MachineSaturationSlider`, `MachineDebugToggleButton`, `MachineScreenBorder`, `MachineScreenImage`, `MachinePoweredOffBanner`, `MachineCommandTextBox`, `MachineSendButton`, `MachineDebuggerPanel`, `MachineDebuggerStepInstButton`, `MachineMonitorTab`, `MachinePrintoutTab`. *(Dla operacji stanów: `MachineStateMenuButton` i skróty `F5`/`F9`, a dla zgodności wstecznej ewentualnie zachowanie `MachineQuickSaveButton` / `MachineQuickLoadButton` obok menu stanów plikowych `SaveState` / `LoadState` — do potwierdzenia przy przeglądzie testów pozostałych 7 maszyn.)*
     - W `PcTemplates.xaml` / `DriveTile`: `PcMachineNoteText`, `PcFloppyAText`, `PcInsertFloppyAButton`, `PcEjectFloppyAButton`, `PcFloppyAWritableCheckBox`, `PcFloppyBText`, `PcInsertFloppyBButton`, `PcEjectFloppyBButton`, `PcFloppyBWritableCheckBox`, `PcXtIdeCheckBox`, `PcHardDiskText`, `PcPickHardDiskButton`, `PcEjectHardDiskButton`, `PcHardDiskWritableCheckBox`, `PcHostFolderConsentCheckBox`, `PcHostFolderStatusText`, `PcCdRomText`, `PcPickCdRomButton`, `PcEjectCdRomButton`, `PcNetworkText`, `PcNetworkConsentCheckBox`. Aby `DriveTile` zachował 100% wstecznej kompatybilności, przyciski wkładania/wysuwania i checkbox zapisu wewnątrz kafelka otrzymują dokładnie powyższe `AutomationId` zamiast generycznych prefiksów z `wpf-app`.
     - W `SerialPortCard.xaml`: wszystkie `Serial*AutomationId` pozostają bez zmian.
   - **Krytyczna uwaga dot. `WpfUiAutomationBridge.cs`**:
     - Analiza `WpfUiAutomationBridge.cs:844–930` pokazuje, że akcja `click` działa na `ButtonBase` (`Button`, `CheckBox`, `RadioButton`, `ToggleButton`), a **nie** przełącza bezpośrednio `TabItem` (`HeaderedContentControl`). Natomiast `select_item` działa na `Selector` (czyli `TabControl` — przez `itemIndex` 0/1/2!).
     - **Rekomendacja projektowa**: albo wyposażyć `TabControl` w `AutomationProperties.AutomationId="PcSideTabControl"` (wtedy MCP używa `select_item` z `itemIndex`), albo zastosować pasek przełączania oparty na 3 `RadioButton` (identycznie jak [PrintoutTabStrip.xaml](file:///c:/Users/przem/source/wpfApp4/src/WpfApp4.Abstractions/Views/PrintoutTabStrip.xaml)) z `AutomationId`: `PcMediaTabButton`, `PcHardwareTabButton`, `PcPortsTabButton` sterującymi widocznością/zawartością sekcji. Zastosowanie `RadioButton` w stylu segmented-tabs (lub `TabControl` + dedykowane przyciski) sprawia, że **działa zarówno `click` w MCP, jak i klawiatura/mysz użytkownika**.
     - **Wirtualizacja zakładek i zwijanych sekcji w `ui_inspect_tree`**: elementy z nieaktywnej zakładki (np. `PcNetworkConsentCheckBox` na zakładce `Porty i I/O`), z zamkniętego `ContextMenu` (`Stan ▾`) lub ze zwiniętej szuflady `MachineDisplayToolbar` pojawiają się w drzewie wizualnym dopiero po przełączeniu zakładki / rozwinięciu paska. Natomiast narzędzia domenowe MCP (`emulator_control`, `emulator_media`, `machine_configure`) działają przez kontrakty na `PcViewModel` niezależnie od stanu zwinięcia UI.

---

## 5. Plan wdrożenia w etapach

### Etap 1: Warstwa wspólna, napędy z `DriveActivity`, poprawki `PcViewModel` i optymalizacja odświeżania
**Pliki do zmiany / utworzenia**:
- `src/WpfApp4.Abstractions/ViewModels/MachineConfigurationEditorViewModel.cs` *(nowy — wspólna logika slotów, zworek, złączy, parametrów płyty, palety kart, znacznika konfliktu `HasConflict` i komunikatów walidatora wyodrębniona z `ConfiguratorViewModel`)*
- `src/WpfApp4.Abstractions/ViewModels/PcHardwareSummaryViewModel.cs` *(lub lekkie rekordy `HardwareSummaryModel` w `WpfApp4.Abstractions` — model przeglądu `PcSummary` dla zwiniętej plakietki i karty sprzętu, wzorowany na `PcHardwareSection.xaml`)*
- `src/WpfApp4.Abstractions/Services/HomeTabNavigationRequest.cs` *(nowy — opcjonalny rekord do nawigacji do konkretnej zakładki Home i przekazania klucza maszyny)*
- `src/Modules/WpfApp4.Modules.Configurator/ViewModels/ConfiguratorViewModel.cs` *(refaktoryzacja na użycie wspólnego `MachineConfigurationEditorViewModel` + obsługa preselekcji maszyny)*
- `src/Modules/WpfApp4.Modules.Pc/Services/PcEmulatorSession.Media.cs` *(wystawienie lekkiego odczytu `DriveActivity` dla FDD `0`/`1` z `Fdc765` oraz HDD z `XtIdeController` / `Wd1003Controller`)*
- `src/Modules/WpfApp4.Modules.Pc/ViewModels/PcViewModel.cs`:
  - Dodanie właściwości `HasHardDisk => _session.HasHardDisk` i `CanToggleXtIde => !_session.IsAt`.
  - Dodanie właściwości aktywności napędów (`FloppyAActivity`, `FloppyBActivity`, `HardDiskActivity` opartych o `DriveActivity`) oraz podsumowania `PcSummary` / plakietek `Expander`ów (`HardwareBadgeText`, `FloppyBadgeText`, `MassStorageBadgeText`, `HostFolderBadgeText`, `CassetteBadgeText`, `PortsNetworkBadgeText`).
  - Nadpisanie `Printout` (`PrintoutPreviewViewModel`) oraz wystawienie `PcPrinterPanel` (`PrinterPanelViewModel` z `PrinterProfileId = "fx80"`, `showSelector: false`), plus komendy `ChoosePrinterFileCommand` / `DetachPrinterFileCommand` i właściwość `PrinterOutputFileText`.
  - Dodanie `TapePathText`, `HasTapeInserted`, `HasCassette`, komend `LoadTapeFileCommand` i `TapeControlCommand(string action)`.
  - Dodanie `ActiveSideTabIndex` (`0` = Nośniki, `1` = Sprzęt, `2` = Porty), `HardwareEditor` (`MachineConfigurationEditorViewModel` dla bieżącego `PcViewModel` + komendy `ApplyConfigurationCommand`, `RevertConfigurationCommand`, `OpenInConfiguratorCommand`), `ResetPending`, `BoardSummaryText`, `HasHostFolderErrors`, `HasHostFolderConflicts`, `HostFoldersSummaryText`, `ConfiguredMediaProblemsText`.
  - Przebudowa `OnMachineTick()` na wzorzec różnicowy (cache poprzednich wartości, brak alokacji dla nieaktywnych zakładek, wywołanie `Serial.Refresh()` i `Printout.Refresh()` gdy potrzebne, aktualizacja `Expansions` tylko po zmianach konfiguracji/języka/zapisu).
- `src/WpfApp4.Abstractions/ViewModels/RasterMachineViewModel.cs`:
  - Dodanie `[ObservableProperty] public partial bool IsDisplayToolbarExpanded { get; set; }`, `public bool HasWavRecording => WavSession is not null;`, `public virtual bool UseRightPanelScrollViewer => true;`, `public virtual double RightPanelMaxWidth => 440;`, oraz opcjonalnej komendy `ResetDisplayOptionsCommand`.

### Etap 2: Uporządkowanie nagłówka, globalnego banera i przewijania w `RasterMachineView.xaml`
**Pliki do zmiany**:
- `src/WpfApp4.Abstractions/Views/RasterMachineView.xaml`:
  - Skonsolidowanie głównego wiersza transportu (zwarty slot Power / Start↔Pauza + `Reset`, `ProfileComboBox`, `SpeedComboBox`), menu **`Stan ▾`** (`MachineStateMenuButton` z `QuickSave`/`QuickLoad`/`SaveState`/`LoadState` + zachowane skróty `F5`/`F9`), `PNG`, opcjonalny `MachineWavRecButton` (`Visibility="{Binding HasWavRecording, ...}"`), `MachineDisplayOptionsToggle` (`Obraz / CRT ▾`) oraz `MachineDebugToggleButton`.
  - Przeniesienie kontrolek CRT (`Phosphor`, `Scanlines`, `FrameBlend`, 3 suwaki + `Reset CRT`) do zwijanej szuflady `MachineDisplayToolbar`.
  - Dodanie globalnego banera `InfoBanner` (`MachineStatusBanner`, `Grid.Row="1"`) pod górnym paskiem z zachowaniem `MachineStatusText`.
  - Warunkowe ominięcie zewnętrznego `ScrollViewer` w `Grid.Column="2"` dla maszyn z `UseRightPanelScrollViewer == false` (PC), powiązanie `MaxWidth` kolumny 2 z `RightPanelMaxWidth` oraz dodanie `GridSplitter` w kolumnie 1.
- **Weryfikacja kompatybilności**: przegląd wizualny i testy dla pozostałych 7 maszyn (`Apple1`, `Console6502`, `Cpm`, `Pet`, `Plus4`, `Trs80`, `Vic20`).

### Etap 3: Wspólne kontrolki `DriveTile`/`SectionExpander` i wielozakładkowe GUI modułu PC
**Pliki do utworzenia / zmiany (z zerowym code-behind logiki w `.xaml.cs`)**:
- `src/WpfApp4.Abstractions/Controls/DriveTile.cs` + styl Fluent w `WpfApp4.Abstractions` *(lekka kontrolka kafelka napędu inspirowana `wpf-app`: realistyczna czołówka z lampką LED `Idle/Read/Write`, obsługa Drag & Drop oraz kliknięcia wywołującego `Command` oparte o `FileDialogs.Show`, własności dla zachowania indywidualnych `AutomationId` na elementach podrzędnych, bez własnych timerów i bez `ShowDialog()`)*
- `src/WpfApp4.Abstractions/Controls/SectionBadgeBehavior.cs` / styl `SectionExpanderStyle` *(właściwości dołączane `Badge` i `BadgeSeverity` / `BadgeBrush` dla `Expander` w stylu Fluent `{DynamicResource ...}`)*
- `src/Modules/WpfApp4.Modules.Pc/Views/PcSidePanelView.xaml` (+ minimalistyczne `.xaml.cs` wyłącznie z `InitializeComponent()`) lub podział na podwidoki:
  - `PcMediaTab.xaml` (`Expander` `SPRZĘT PC` z `PcSummary`, `UniformGrid Columns="2"` z `DriveTile` dla `A:`/`B:` oraz `C:`/`CD-ROM` lub `D:`, poprawione `HasHardDisk`, `Expander` `FOLDER HOSTA` z listą ścieżek i konfliktów, `Expander` `MAGNETOFON`, ostrzeżenie `ConfiguredMediaProblems`)
  - `PcHardwareTab.xaml` (`PcSummary`, `Expander` `PŁYTA GŁÓWNA I PAMIĘĆ`, `Expander` `GNIAZDA ROZSZERZEŃ` z kafelkami slotów, zasobami hex, złączami i ikoną `⚠`, edytor zworek/złączy wybranej karty, `Expander` `WALIDATOR KONFIGURACJI`, przycisk `Konfiguruj…`)
  - `PcPortsTab.xaml` (`Expander` `SIEĆ NE2000` ze statystykami i zgodą, `Expander` `PORT SZEREGOWY COM1` z `SerialPortCard` i notką dla myszy COM1, `Expander` `DRUKARKA LPT1` z `PrinterCard` + wyjście do pliku `.prn`, `Expander` `DŹWIĘK I KONTROLERY`)
- `src/Modules/WpfApp4.Modules.Pc/Resources/PcTemplates.xaml`:
  - Osadzenie banera `resetPending` (`InfoBanner`) + `MachineNoteText`, paska 3 zakładek (`PcSideTabControl` / `RadioButton` segmented tabs) i treści zakładek wewnątrz `PcSidePanel`.

**Nowe `AutomationProperties.AutomationId` do dodania (obok wszystkich zachowanych)**:
- Pasek wspólny `RasterMachineView`: `MachineStateMenuButton`, `MachineDisplayOptionsToggle`, `MachineDisplayToolbar`, `MachineWavRecButton`, `MachineStatusBanner`, `MachinePanelSplitter`
- Nawigacja i konfiguracja: `PcSideTabControl`, `PcMediaTabButton`, `PcHardwareTabButton`, `PcPortsTabButton`, `PcResetPendingBanner`, `PcApplyConfigButton`, `PcRevertConfigButton`, `PcOpenConfiguratorButton`
- Przegląd sprzętu, `Expander`y i sloty: `PcSummaryExpander`, `PcFloppyExpander`, `PcMassStorageExpander`, `PcHostFolderExpander`, `PcCassetteExpander`, `PcSlotsList`, `PcAddCardButton`, `PcPaletteList`, `PcIssuesList`, `PcBoardRamCombo`, `PcBoardClockCombo`
- Kafelki napędów i media dodatkowe: `PcFloppyAFace`, `PcFloppyALed`, `PcFloppyBFace`, `PcFloppyBLed`, `PcHardDiskFace`, `PcHardDiskLed`, `PcCdRomFace`, `PcHostFolderErrorText`, `PcHostFolderConflictsText`, `PcConfiguredMediaProblemsText`, `PcTapeText`, `PcTapeLoadButton`, `PcTapePlayButton`, `PcTapeStopButton`, `PcTapeRewindButton`, `PcTapeRecordButton`, `PcTapeEjectButton`
- Porty i drukarka: `PcPrinterFileText`, `PcChoosePrinterFileButton`, `PcDetachPrinterFileButton`, `PcIoSummaryText`

### Etap 4: Lokalizacja (`Strings.resx` / `Strings.pl.resx`) i nawigacja
> [!IMPORTANT]
> Test `PcResourceTests.KeysUsedByCodeAndXaml_ExistInBothResx` w [PcViewModelTests.cs](file:///c:/Users/przem/source/wpfApp4/tests/Modules/WpfApp4.Modules.Pc.Tests/PcViewModelTests.cs) skanuje automatycznie wszystkie pliki `.cs` i `.xaml` w `src/Modules/WpfApp4.Modules.Pc` i wymaga obecności każdego klucza `Pc_*` w obu plikach zasobów.

**Przykładowy zestaw nowych kluczy do dodania w `src/WpfApp4/Resources/Strings.resx` i `Strings.pl.resx`**:

| Klucz | `en-US` (`Strings.resx`) | `pl-PL` (`Strings.pl.resx`) |
|---|---|---|
| `Pc_Tab_Media` | `Drives & Media` | `Napędy i nośniki` |
| `Pc_Tab_Hardware` | `Hardware & Cards` | `Sprzęt i karty` |
| `Pc_Tab_Ports` | `Ports & I/O` | `Porty i I/O` |
| `Pc_Section_Hardware` | `PC HARDWARE` | `SPRZĘT PC` |
| `Pc_Section_Floppies` | `FLOPPY DRIVES` | `DYSKIETKI` |
| `Pc_Section_MassStorage` | `HARD DISK & CD-ROM` | `DYSK TWARDY I CD-ROM` |
| `Pc_Section_HostFolder` | `HOST FOLDER` | `FOLDER HOSTA` |
| `Pc_ResetPendingBanner` | `Hardware configuration changed. Apply (reset) to rebuild the machine.` | `Konfiguracja sprzętu została zmieniona. Kliknij Zastosuj (Reset), aby przebudować maszynę.` |
| `Pc_ApplyConfig` | `Apply (Reset)` | `Zastosuj (Reset)` |
| `Pc_RevertConfig` | `Revert` | `Cofnij` |
| `Pc_OpenConfigurator` | `Configure...` | `Konfiguruj…` |
| `Pc_HddControllerBuiltIn` | `Controller: WD1003 (built-in)` | `Kontroler: WD1003 (wbudowany)` |
| `Pc_HddControllerXtIde` | `Controller: XT-IDE (ISA)` | `Kontroler: XT-IDE (ISA)` |
| `Pc_HostFolder_Paths` | `Shared folders: {0}` | `Udostępnione foldery: {0}` |
| `Pc_HostFolder_ConflictsCount` | `Write conflicts (.conflict-*): {0}` | `Konflikty zapisu (.conflict-*): {0}` |
| `Pc_ConfiguredMediaProblemsHeader` | `Unmounted configured media:` | `Niezamontowane nośniki z konfiguracji:` |
| `Pc_TapeHeader` | `Cassette deck` | `Magnetofon kasetowy` |
| `Pc_NoTape` | `No tape` | `Brak kasety` |
| `Pc_Tape_Play` / `Stop` / `Rewind` / `Record` | `Play` / `Stop` / `Rewind` / `Record` | `Odtwórz` / `Stop` / `Przewiń` / `Nagraj` |
| `Pc_SerialMouseActiveHint` | `Microsoft serial mouse is attached to COM1 (RS-232 cable inactive).` | `Do portu COM1 podpięta jest mysz szeregowa Microsoft (kabel RS-232 nieaktywny).` |
| `Pc_PrinterFileLabel` | `Printer file: {0}` | `Plik drukarki: {0}` |
| `Pc_PrinterFileChoose` / `Detach` | `Output file...` / `Stop file` | `Plik wyjściowy...` / `Odłącz plik` |
| `Pc_IoSummaryHeader` | `Sound & Input Devices` | `Urządzenia dźwięku i wejścia` |
| `Emulator_StateMenuButton` | `State` | `Stan` |
| `Emulator_DisplayOptionsButton` | `Display / CRT` | `Obraz / CRT` |

*(Dla części `Sprzęt i karty` należy wykorzystać istniejące klucze `Configurator_*`, m.in. `Configurator_Apply`, `Configurator_Revert`, `Configurator_Slots`, `Configurator_Palette`, `Configurator_Issues`, `Configurator_Valid`, `Configurator_Invalid`, bez tworzenia zbędnych duplikatów.)*

### Etap 5: Testy xUnit oraz weryfikacja w działającej aplikacji przez MCP

#### 5.1. Nowe i rozszerzone testy xUnit
1. **`tests/Modules/WpfApp4.Modules.Pc.Tests/PcViewModelTests.cs`**:
   - Test dla AT/386 (`pc5170-ega` / `pc386-vga`): `HasHardDisk == true` mimo `HasXtIde == false`, a `CanToggleXtIde == false`.
   - Test `DriveActivity` dla FDD i HDD: po wykonaniu odczytu/zapisu w sesji i wywołaniu `OnMachineTick()` stan lampki (`FloppyAActivity` / `HardDiskActivity`) odzwierciedla `Read`/`Write` i wraca do `Idle` bez zbędnych powiadomień.
   - Test `PrinterPanel` i `Printout`: po zamontowaniu `lpt1-printer` `PcPrinterPanel.IsAvailable == true` i `Printout.IsAvailable == true`; po zapisie pliku wyjściowego `PrinterOutputFileText` odzwierciedla ścieżkę.
   - Test `Serial`: przy `HasCom1 == true` i wywołaniu `OnMachineTick()` (na aktywnej zakładce Porty) dane z `SerialLink` trafiają do `Serial.StatusText` / `OutputText`.
   - Test `ResetPending` i `ApplyConfigurationCommand` / `RevertConfigurationCommand`: zmiana karty przez `HardwareEditor` ustawia `ResetPending == true` bez natychmiastowego resetu, a `Apply` resetuje i zeruje `ResetPending`.
   - Test regresji alokacji/powiadomień: dwa kolejne wywołania `OnMachineTick()` bez zmiany stanu maszyny nie emitują nadmiarowych zdarzeń `PropertyChanged` dla właściwości statycznych/flag i nie tworzą nowej instancji `Expansions`.
   - Test `PcResourceTests.KeysUsedByCodeAndXaml_ExistInBothResx` przechodzący z 0 brakujących kluczy.
2. **`tests/WpfApp4.Abstractions.Tests/`**:
   - Testy jednostkowe dla `MachineConfigurationEditorViewModel` (sloty, zworki, złącza, wykrywanie konfliktów walidatora), `DriveTile` (brak własnego timera, użycie `FileDialogs.Show` przez interfejs/komendę) oraz `IsDisplayToolbarExpanded` w `RasterMachineViewModel`.
3. **Pełna kompilacja i testy rozwiązania** (`0` błędów, `0` ostrzeżeń):
   ```powershell
   dotnet build WpfApp4.slnx --nologo -v minimal
   dotnet test WpfApp4.slnx --no-build --nologo -v minimal
   ```

#### 5.2. Scenariusz weryfikacji uruchomieniowej (`wpfapp4-runtime` MCP)
Po uruchomieniu aplikacji `WpfApp4` przeprowadzić weryfikację na żywo dla trzech profili (`pc5150-cga`, `pc5170-ega`, `pc386-vga`):
1. **Sprawdzenie paska górnego, menu `Stan ▾` i zrzutu ekranu**:
   - `windows_list` → `ui_inspect_tree`: zweryfikować zwarty pasek górny, menu `MachineStateMenuButton` (`Stan ▾`), kliknąć `MachineDisplayOptionsToggle` (`ui_interact` `click`), sprawdzić widoczność `MachineCrtStrengthSlider` i ponowne zwinięcie, wykonać `window_control` `screenshot` w celu oceny wizualnej proporcji monitora, `GridSplitter` i prawego panelu.
2. **Weryfikacja zakładki 0 (`Napędy i nośniki`), kafelków `DriveTile` i profilu AT/386**:
   - Przełączyć profil na `pc5170-ega` lub `pc386-vga` (`emulator_control` `select_profile`), sprawdzić przez `ui_inspect_tree`, że `PcFloppyExpander` i `PcMassStorageExpander` układają kafelki w 2 kolumnach (`UniformGrid`), `PcPickHardDiskButton` ma `IsEnabled = True` (naprawa błędu WD1003!), a `PcXtIdeCheckBox` nie myli użytkownika na AT.
   - Zamontować nośniki (`emulator_media` / `file_dialog`), przetestować zwinięcie `PcSummaryExpander` (czy plakietka `Section.Badge` aktualizuje się poprawnie) oraz `PcHostFolderConsentCheckBox` przy skonfigurowanym `hdd-folder`.
3. **Weryfikacja zakładki 1 (`Sprzęt i karty`) i przepływu `resetPending`**:
   - Przełączyć na zakładkę `Sprzęt i karty` (`PcHardwareTabButton` / `PcSideTabControl`), dodać kartę `sb` z palety i zmienić zworkę IRQ: upewnić się, że pojawia się baner `PcResetPendingBanner` bez natychmiastowego resetu maszyny.
   - Włożyć jednocześnie `adlib` i `sb` w konfiguracji roboczej, sprawdzić, że lista `PcIssuesList` oraz wskaźnik `⚠` raportują konflikt zasobów, a `PcApplyConfigButton` odmawia zastosowania z czytelnym komunikatem; usunąć konflikt, kliknąć `PcApplyConfigButton` i potwierdzić reset + aktualizację `ActiveConfiguration`.
   - Kliknąć `PcOpenConfiguratorButton` (`Konfiguruj…`) i potwierdzić przejście do `ConfiguratorView` z wybraną właściwą instancją (`pc` / `pc-2`).
4. **Weryfikacja zakładki 2 (`Porty i I/O`)**:
   - Wpiąć `com1` oraz `lpt1-printer`, przełączyć na zakładkę `Porty i I/O`: sprawdzić obecność `SerialDeviceComboBox`, wykonać test `loopback` przez `serial_send`, zweryfikować aktualizację `SerialOutputTextBox` w UI oraz pojawienie się `MachinePrintoutTab` i `PrinterCard` dla LPT1.
   - Na profilu `pc386-vga` z `ne2000` potwierdzić widoczność `PcNetworkText` i `PcNetworkConsentCheckBox` oraz sprawdzić brak regresji na innej maszynie korzystającej z `RasterMachineView` (np. `vic20` lub `plus4`).
