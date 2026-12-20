# Analiza infrastruktury peryferiów dziewięciu maszyn

## Cel i zakres

Przegląd kodu i plików związanych z [planem peryferiów](2026-12-20-new-machines-peripherals-design.md). Obejmuje magistrale, sesje, UI, kontrakty, urządzenia, MCP i testy. Stan ustalono przez odczyt kodu i wyszukiwanie odwołań. Nie uruchamiano emulatorów ani testów.

## Stan

Projekt. Aktualizacja 2026-12-20.

## Wnioski

- Plan wymaga inwentaryzacji sprzętu dla każdego modelu i rozszerzenia. Nie każda maszyna ma wszystkie cztery rodzaje portów. CreatiVision nie ma zadania w planie.
- `IEmulatorRuntimeController` już udostępnia `InsertDisk`, `EjectDisk`, `LoadTape` i `TapeControl`. Bazowe metody `RasterMachineViewModel` zwracają `false`. Sesja może obsługiwać nośnik, choć MCP jeszcze go nie udostępnia.
- W przeszukanym kodzie nie znaleziono `IEmulatorDiskController`, `IEmulatorTapeController` ani `CentronicsPrinterPort`. Plan powinien wskazać istniejące kontrakty i klasy lub jawnie zaproponować nowe. `PrinterHost` i `PrintCapture` obsługują wybór i przechwytywanie wydruku, a połączenie z liniami sprzętu pozostaje zadaniem magistrali.
- `ExpansionDefinition`, `ExpansionSet` i `ExpansionInfo` już istnieją. Rozszerzenia muszą uwzględniać dostępność, reset, zapis wyboru i odtwarzanie. Stałe porty wymagają odrębnego rozpatrzenia.
- Wszystkie dziewięć wpisów ma według skryptu 20/20 ukończonych pól checklisty. Ten wynik nie dowodzi obsługi planowanych peryferiów.

## Maszyny

| Maszyna | Ustalenia i praca |
|---|---|
| SVI | `SviBus` ma dekodowanie PPI pod `0x98–0x9A`. Nie znaleziono w sesji metod montowania kasety lub dysku. Zweryfikować wariant Super Expander i dekodowanie portów przed dodaniem FDC. |
| Atom | `AtomBus` zawiera PPI i VIA. Plan błędnie przypisuje drukarkę do PPI; opis sprzętu wskazuje VIA. FDC 8271 wymaga sprawdzenia dostępności modelu układu, pamięci dodatkowej i DOS ROM. |
| CreatiVision | Magistrala i sesja obsługują PIA oraz kartridże. Brak zadania w planie. Najpierw ustalić, które urządzenia i warianty mają wejść do zakresu. |
| Sord M5 | `SordM5Bus` ma rejestr `_tapePrinterStatus` pod `0x40`. Trzeba określić znaczenie bitów, kierunki i strobe/ACK. Sam rejestr nie realizuje transmisji kasetowej. |
| Einstein | `EinsteinBus` ma WD1793 i PIO. FDC jest dekodowany pod `0x18–0x1B`, sterowanie pod `0x23`, PIO pod `0x30–0x33`. Sesja traktuje obraz dysku jako kartridż i odtwarza maszynę przy montowaniu. Zmiana na napędy wymaga sprawdzenia resetu, zapisu i zgodności stanów. |
| MTX | `MtxBus` ma dekodowanie klawiatury i CTC w modelu magistrali. Planowane porty FDX/SDX i kasety wymagają potwierdzenia dla wybranego rozszerzenia. Sesja nie wystawia operacji nośników. |
| BBC Micro | `BbcMicroBus` ma dwie VIA i WD1793. Odczyt ACIA i Serial ULA jest uproszczony, zapisy są pomijane. Sesja ma dwa napędy z obrazami tylko do odczytu. Kaseta i RS-423 powinny współdzielić ACIA oraz przełączanie Serial ULA. Obsługa dysku wymaga wystawienia metod VM przez właściwy kontrakt runtime. |
| Oric | `OricBus` ma VIA, WD1793 i odtwarzanie impulsów TAP przy włączonym silniku. Sesja i VM mają kasetę oraz dwa napędy, a XAML ma ich kafelki. Obrazy Oric są tylko do odczytu. Snapshot magistrali nie zawiera pozycji i czasu kasety — sprawdzić odtwarzanie stanu w połowie taśmy. Drukarka i szeregowy wymagają osobnej analizy. |
| CoCo / Dragon | `CoCoBus` ma dwie PIA. `CassetteMotorOn` czyta `Pia2.Ca2`, a `Cb2` steruje DAC. Plan wskazuje CB2 dla silnika, co wymaga korekty. CoCo i Dragon mają osobne profile, więc mapy rozszerzeń należy sprawdzić osobno. W drzewie roboczym są już zmiany CoCo. |

## Infrastruktura

1. Magistrala i układ urządzenia odpowiadają za dekodowanie, kierunek sygnałów, aktywne poziomy, przerwania i taktowanie. Zachować brak alokacji na cykl i mierzyć koszt wyłączonych rozszerzeń.
2. Sesja zarządza maszyną, wątkiem i stanem nośników. `MediaLocks` wymaga blokady `Sync` przed blokadą sesji oraz `Claim` przy montowaniu. Dla zapisu używać `MediaFileVersion.Of`, `PathToWrite`, `Wrote` i zachować zwróconą ścieżkę.
3. VM przekazuje operacje do sesji i zgłasza zmiany właściwości. Metody bazowe zwracające `false` wymagają nadpisania. XAML używa `DriveTile`; zweryfikować widoczność i powiązania w działającym UI.
4. MCP kieruje `emulator_media` do `IEmulatorRuntimeController`; drukarki i serial wymagają odpowiednich interfejsów oraz obsługi w VM. `printer_raw` i `serial_attach` same nie potwierdzają transmisji przez emulowane rejestry.
5. `SerialLink` i fabryki urządzeń szeregowych obsługują stronę hosta. Układ UART i sygnały, w tym wybór trybu i przerwania, trzeba połączyć po stronie maszyny. `Wd1793` i `IDiskImage` nie zapewniają automatycznie zgodności formatów `.dsk`.

## Kolejność weryfikacji

1. Potwierdzić dokumentacją sprzętową adresy, bity, warianty i dostępność ROM. Określić zakres `n/a`.
2. Dla każdej maszyny przetestować rejestry, sygnały, przerwania, zapis i odtworzenie stanu. Użyć plików testowych bez chronionych ROM w repozytorium.
3. Sprawdzić montowanie, odmowę przy zajętym pliku i zapis po zewnętrznej zmianie pliku.
4. Uruchomić testy odpowiednich projektów, następnie sprawdzić działające ładowanie i transmisję przez MCP. Dla zmian UI obejrzeć zrzut ekranu.
5. Uzupełnić checklistę, roadmapę, kartę maszyny i dokumentację MCP stosownie do zmian.

## Wykaz plików

Poniższy wykaz obejmuje pliki bezpośrednio związane z maszynami oraz ich testy. Pliki projektu określają dalsze zależności kompilacji.

### Svi

- [src/Emulation/WpfApp4.Emu.Machines.Svi/SviBus.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Svi/SviBus.cs)
- [src/Emulation/WpfApp4.Emu.Machines.Svi/SviMachine.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Svi/SviMachine.cs)
- [src/Emulation/WpfApp4.Emu.Machines.Svi/WpfApp4.Emu.Machines.Svi.csproj](../../../src/Emulation/WpfApp4.Emu.Machines.Svi/WpfApp4.Emu.Machines.Svi.csproj)
- [src/Modules/WpfApp4.Modules.Svi/Resources/SviBadge.xaml](../../../src/Modules/WpfApp4.Modules.Svi/Resources/SviBadge.xaml)
- [src/Modules/WpfApp4.Modules.Svi/Resources/SviTemplates.xaml](../../../src/Modules/WpfApp4.Modules.Svi/Resources/SviTemplates.xaml)
- [src/Modules/WpfApp4.Modules.Svi/Services/SviEmulatorSession.cs](../../../src/Modules/WpfApp4.Modules.Svi/Services/SviEmulatorSession.cs)
- [src/Modules/WpfApp4.Modules.Svi/SviModule.cs](../../../src/Modules/WpfApp4.Modules.Svi/SviModule.cs)
- [src/Modules/WpfApp4.Modules.Svi/ViewModels/SviViewModel.cs](../../../src/Modules/WpfApp4.Modules.Svi/ViewModels/SviViewModel.cs)
- [src/Modules/WpfApp4.Modules.Svi/Views/SviView.xaml](../../../src/Modules/WpfApp4.Modules.Svi/Views/SviView.xaml)
- [src/Modules/WpfApp4.Modules.Svi/Views/SviView.xaml.cs](../../../src/Modules/WpfApp4.Modules.Svi/Views/SviView.xaml.cs)
- [src/Modules/WpfApp4.Modules.Svi/WpfApp4.Modules.Svi.csproj](../../../src/Modules/WpfApp4.Modules.Svi/WpfApp4.Modules.Svi.csproj)
- [tests/Emulation/WpfApp4.Emu.Machines.Svi.Tests/SviMachineTests.cs](../../../tests/Emulation/WpfApp4.Emu.Machines.Svi.Tests/SviMachineTests.cs)
- [tests/Emulation/WpfApp4.Emu.Machines.Svi.Tests/WpfApp4.Emu.Machines.Svi.Tests.csproj](../../../tests/Emulation/WpfApp4.Emu.Machines.Svi.Tests/WpfApp4.Emu.Machines.Svi.Tests.csproj)
- [tests/Modules/WpfApp4.Modules.Svi.Tests/SviModuleTests.cs](../../../tests/Modules/WpfApp4.Modules.Svi.Tests/SviModuleTests.cs)
- [tests/Modules/WpfApp4.Modules.Svi.Tests/WpfApp4.Modules.Svi.Tests.csproj](../../../tests/Modules/WpfApp4.Modules.Svi.Tests/WpfApp4.Modules.Svi.Tests.csproj)

### Atom

- [src/Emulation/WpfApp4.Emu.Machines.Atom/AtomBus.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Atom/AtomBus.cs)
- [src/Emulation/WpfApp4.Emu.Machines.Atom/AtomMachine.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Atom/AtomMachine.cs)
- [src/Emulation/WpfApp4.Emu.Machines.Atom/WpfApp4.Emu.Machines.Atom.csproj](../../../src/Emulation/WpfApp4.Emu.Machines.Atom/WpfApp4.Emu.Machines.Atom.csproj)
- [src/Modules/WpfApp4.Modules.Atom/AtomModule.cs](../../../src/Modules/WpfApp4.Modules.Atom/AtomModule.cs)
- [src/Modules/WpfApp4.Modules.Atom/Resources/AtomBadge.xaml](../../../src/Modules/WpfApp4.Modules.Atom/Resources/AtomBadge.xaml)
- [src/Modules/WpfApp4.Modules.Atom/Resources/AtomTemplates.xaml](../../../src/Modules/WpfApp4.Modules.Atom/Resources/AtomTemplates.xaml)
- [src/Modules/WpfApp4.Modules.Atom/Services/AtomEmulatorSession.cs](../../../src/Modules/WpfApp4.Modules.Atom/Services/AtomEmulatorSession.cs)
- [src/Modules/WpfApp4.Modules.Atom/ViewModels/AtomViewModel.cs](../../../src/Modules/WpfApp4.Modules.Atom/ViewModels/AtomViewModel.cs)
- [src/Modules/WpfApp4.Modules.Atom/Views/AtomView.xaml](../../../src/Modules/WpfApp4.Modules.Atom/Views/AtomView.xaml)
- [src/Modules/WpfApp4.Modules.Atom/Views/AtomView.xaml.cs](../../../src/Modules/WpfApp4.Modules.Atom/Views/AtomView.xaml.cs)
- [src/Modules/WpfApp4.Modules.Atom/WpfApp4.Modules.Atom.csproj](../../../src/Modules/WpfApp4.Modules.Atom/WpfApp4.Modules.Atom.csproj)
- [tests/Emulation/WpfApp4.Emu.Machines.Atom.Tests/AtomMachineTests.cs](../../../tests/Emulation/WpfApp4.Emu.Machines.Atom.Tests/AtomMachineTests.cs)
- [tests/Emulation/WpfApp4.Emu.Machines.Atom.Tests/WpfApp4.Emu.Machines.Atom.Tests.csproj](../../../tests/Emulation/WpfApp4.Emu.Machines.Atom.Tests/WpfApp4.Emu.Machines.Atom.Tests.csproj)
- [tests/Modules/WpfApp4.Modules.Atom.Tests/AtomModuleTests.cs](../../../tests/Modules/WpfApp4.Modules.Atom.Tests/AtomModuleTests.cs)
- [tests/Modules/WpfApp4.Modules.Atom.Tests/WpfApp4.Modules.Atom.Tests.csproj](../../../tests/Modules/WpfApp4.Modules.Atom.Tests/WpfApp4.Modules.Atom.Tests.csproj)

### CreatiVision

- [src/Emulation/WpfApp4.Emu.Machines.CreatiVision/CreatiVisionBus.cs](../../../src/Emulation/WpfApp4.Emu.Machines.CreatiVision/CreatiVisionBus.cs)
- [src/Emulation/WpfApp4.Emu.Machines.CreatiVision/CreatiVisionMachine.cs](../../../src/Emulation/WpfApp4.Emu.Machines.CreatiVision/CreatiVisionMachine.cs)
- [src/Emulation/WpfApp4.Emu.Machines.CreatiVision/WpfApp4.Emu.Machines.CreatiVision.csproj](../../../src/Emulation/WpfApp4.Emu.Machines.CreatiVision/WpfApp4.Emu.Machines.CreatiVision.csproj)
- [src/Modules/WpfApp4.Modules.CreatiVision/CreatiVisionModule.cs](../../../src/Modules/WpfApp4.Modules.CreatiVision/CreatiVisionModule.cs)
- [src/Modules/WpfApp4.Modules.CreatiVision/Resources/CreatiVisionBadge.xaml](../../../src/Modules/WpfApp4.Modules.CreatiVision/Resources/CreatiVisionBadge.xaml)
- [src/Modules/WpfApp4.Modules.CreatiVision/Resources/CreatiVisionTemplates.xaml](../../../src/Modules/WpfApp4.Modules.CreatiVision/Resources/CreatiVisionTemplates.xaml)
- [src/Modules/WpfApp4.Modules.CreatiVision/Services/CreatiVisionEmulatorSession.cs](../../../src/Modules/WpfApp4.Modules.CreatiVision/Services/CreatiVisionEmulatorSession.cs)
- [src/Modules/WpfApp4.Modules.CreatiVision/ViewModels/CreatiVisionViewModel.cs](../../../src/Modules/WpfApp4.Modules.CreatiVision/ViewModels/CreatiVisionViewModel.cs)
- [src/Modules/WpfApp4.Modules.CreatiVision/Views/CreatiVisionView.xaml](../../../src/Modules/WpfApp4.Modules.CreatiVision/Views/CreatiVisionView.xaml)
- [src/Modules/WpfApp4.Modules.CreatiVision/Views/CreatiVisionView.xaml.cs](../../../src/Modules/WpfApp4.Modules.CreatiVision/Views/CreatiVisionView.xaml.cs)
- [src/Modules/WpfApp4.Modules.CreatiVision/WpfApp4.Modules.CreatiVision.csproj](../../../src/Modules/WpfApp4.Modules.CreatiVision/WpfApp4.Modules.CreatiVision.csproj)
- [tests/Emulation/WpfApp4.Emu.Machines.CreatiVision.Tests/CreatiVisionMachineTests.cs](../../../tests/Emulation/WpfApp4.Emu.Machines.CreatiVision.Tests/CreatiVisionMachineTests.cs)
- [tests/Emulation/WpfApp4.Emu.Machines.CreatiVision.Tests/WpfApp4.Emu.Machines.CreatiVision.Tests.csproj](../../../tests/Emulation/WpfApp4.Emu.Machines.CreatiVision.Tests/WpfApp4.Emu.Machines.CreatiVision.Tests.csproj)
- [tests/Modules/WpfApp4.Modules.CreatiVision.Tests/CreatiVisionModuleTests.cs](../../../tests/Modules/WpfApp4.Modules.CreatiVision.Tests/CreatiVisionModuleTests.cs)
- [tests/Modules/WpfApp4.Modules.CreatiVision.Tests/WpfApp4.Modules.CreatiVision.Tests.csproj](../../../tests/Modules/WpfApp4.Modules.CreatiVision.Tests/WpfApp4.Modules.CreatiVision.Tests.csproj)

### SordM5

- [src/Emulation/WpfApp4.Emu.Machines.SordM5/SordM5Bus.cs](../../../src/Emulation/WpfApp4.Emu.Machines.SordM5/SordM5Bus.cs)
- [src/Emulation/WpfApp4.Emu.Machines.SordM5/SordM5Machine.cs](../../../src/Emulation/WpfApp4.Emu.Machines.SordM5/SordM5Machine.cs)
- [src/Emulation/WpfApp4.Emu.Machines.SordM5/WpfApp4.Emu.Machines.SordM5.csproj](../../../src/Emulation/WpfApp4.Emu.Machines.SordM5/WpfApp4.Emu.Machines.SordM5.csproj)
- [src/Modules/WpfApp4.Modules.SordM5/Resources/SordM5Badge.xaml](../../../src/Modules/WpfApp4.Modules.SordM5/Resources/SordM5Badge.xaml)
- [src/Modules/WpfApp4.Modules.SordM5/Resources/SordM5Templates.xaml](../../../src/Modules/WpfApp4.Modules.SordM5/Resources/SordM5Templates.xaml)
- [src/Modules/WpfApp4.Modules.SordM5/Services/SordM5EmulatorSession.cs](../../../src/Modules/WpfApp4.Modules.SordM5/Services/SordM5EmulatorSession.cs)
- [src/Modules/WpfApp4.Modules.SordM5/SordM5Module.cs](../../../src/Modules/WpfApp4.Modules.SordM5/SordM5Module.cs)
- [src/Modules/WpfApp4.Modules.SordM5/ViewModels/SordM5ViewModel.cs](../../../src/Modules/WpfApp4.Modules.SordM5/ViewModels/SordM5ViewModel.cs)
- [src/Modules/WpfApp4.Modules.SordM5/Views/SordM5View.xaml](../../../src/Modules/WpfApp4.Modules.SordM5/Views/SordM5View.xaml)
- [src/Modules/WpfApp4.Modules.SordM5/Views/SordM5View.xaml.cs](../../../src/Modules/WpfApp4.Modules.SordM5/Views/SordM5View.xaml.cs)
- [src/Modules/WpfApp4.Modules.SordM5/WpfApp4.Modules.SordM5.csproj](../../../src/Modules/WpfApp4.Modules.SordM5/WpfApp4.Modules.SordM5.csproj)
- [tests/Emulation/WpfApp4.Emu.Machines.SordM5.Tests/MachineTests.cs](../../../tests/Emulation/WpfApp4.Emu.Machines.SordM5.Tests/MachineTests.cs)
- [tests/Emulation/WpfApp4.Emu.Machines.SordM5.Tests/WpfApp4.Emu.Machines.SordM5.Tests.csproj](../../../tests/Emulation/WpfApp4.Emu.Machines.SordM5.Tests/WpfApp4.Emu.Machines.SordM5.Tests.csproj)
- [tests/Modules/WpfApp4.Modules.SordM5.Tests/SordM5ModuleTests.cs](../../../tests/Modules/WpfApp4.Modules.SordM5.Tests/SordM5ModuleTests.cs)
- [tests/Modules/WpfApp4.Modules.SordM5.Tests/WpfApp4.Modules.SordM5.Tests.csproj](../../../tests/Modules/WpfApp4.Modules.SordM5.Tests/WpfApp4.Modules.SordM5.Tests.csproj)

### Einstein

- [src/Emulation/WpfApp4.Emu.Machines.Einstein/EinsteinBus.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Einstein/EinsteinBus.cs)
- [src/Emulation/WpfApp4.Emu.Machines.Einstein/EinsteinMachine.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Einstein/EinsteinMachine.cs)
- [src/Emulation/WpfApp4.Emu.Machines.Einstein/WpfApp4.Emu.Machines.Einstein.csproj](../../../src/Emulation/WpfApp4.Emu.Machines.Einstein/WpfApp4.Emu.Machines.Einstein.csproj)
- [src/Modules/WpfApp4.Modules.Einstein/EinsteinModule.cs](../../../src/Modules/WpfApp4.Modules.Einstein/EinsteinModule.cs)
- [src/Modules/WpfApp4.Modules.Einstein/Resources/EinsteinBadge.xaml](../../../src/Modules/WpfApp4.Modules.Einstein/Resources/EinsteinBadge.xaml)
- [src/Modules/WpfApp4.Modules.Einstein/Resources/EinsteinTemplates.xaml](../../../src/Modules/WpfApp4.Modules.Einstein/Resources/EinsteinTemplates.xaml)
- [src/Modules/WpfApp4.Modules.Einstein/Services/EinsteinEmulatorSession.cs](../../../src/Modules/WpfApp4.Modules.Einstein/Services/EinsteinEmulatorSession.cs)
- [src/Modules/WpfApp4.Modules.Einstein/ViewModels/EinsteinViewModel.cs](../../../src/Modules/WpfApp4.Modules.Einstein/ViewModels/EinsteinViewModel.cs)
- [src/Modules/WpfApp4.Modules.Einstein/Views/EinsteinView.xaml](../../../src/Modules/WpfApp4.Modules.Einstein/Views/EinsteinView.xaml)
- [src/Modules/WpfApp4.Modules.Einstein/Views/EinsteinView.xaml.cs](../../../src/Modules/WpfApp4.Modules.Einstein/Views/EinsteinView.xaml.cs)
- [src/Modules/WpfApp4.Modules.Einstein/WpfApp4.Modules.Einstein.csproj](../../../src/Modules/WpfApp4.Modules.Einstein/WpfApp4.Modules.Einstein.csproj)
- [tests/Emulation/WpfApp4.Emu.Machines.Einstein.Tests/MachineTests.cs](../../../tests/Emulation/WpfApp4.Emu.Machines.Einstein.Tests/MachineTests.cs)
- [tests/Emulation/WpfApp4.Emu.Machines.Einstein.Tests/WpfApp4.Emu.Machines.Einstein.Tests.csproj](../../../tests/Emulation/WpfApp4.Emu.Machines.Einstein.Tests/WpfApp4.Emu.Machines.Einstein.Tests.csproj)
- [tests/Modules/WpfApp4.Modules.Einstein.Tests/EinsteinModuleTests.cs](../../../tests/Modules/WpfApp4.Modules.Einstein.Tests/EinsteinModuleTests.cs)
- [tests/Modules/WpfApp4.Modules.Einstein.Tests/WpfApp4.Modules.Einstein.Tests.csproj](../../../tests/Modules/WpfApp4.Modules.Einstein.Tests/WpfApp4.Modules.Einstein.Tests.csproj)

### Mtx

- [src/Emulation/WpfApp4.Emu.Machines.Mtx/MtxBus.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Mtx/MtxBus.cs)
- [src/Emulation/WpfApp4.Emu.Machines.Mtx/MtxMachine.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Mtx/MtxMachine.cs)
- [src/Emulation/WpfApp4.Emu.Machines.Mtx/WpfApp4.Emu.Machines.Mtx.csproj](../../../src/Emulation/WpfApp4.Emu.Machines.Mtx/WpfApp4.Emu.Machines.Mtx.csproj)
- [src/Modules/WpfApp4.Modules.Mtx/MtxModule.cs](../../../src/Modules/WpfApp4.Modules.Mtx/MtxModule.cs)
- [src/Modules/WpfApp4.Modules.Mtx/Resources/MtxBadge.xaml](../../../src/Modules/WpfApp4.Modules.Mtx/Resources/MtxBadge.xaml)
- [src/Modules/WpfApp4.Modules.Mtx/Resources/MtxTemplates.xaml](../../../src/Modules/WpfApp4.Modules.Mtx/Resources/MtxTemplates.xaml)
- [src/Modules/WpfApp4.Modules.Mtx/Services/MtxEmulatorSession.cs](../../../src/Modules/WpfApp4.Modules.Mtx/Services/MtxEmulatorSession.cs)
- [src/Modules/WpfApp4.Modules.Mtx/ViewModels/MtxViewModel.cs](../../../src/Modules/WpfApp4.Modules.Mtx/ViewModels/MtxViewModel.cs)
- [src/Modules/WpfApp4.Modules.Mtx/Views/MtxView.xaml](../../../src/Modules/WpfApp4.Modules.Mtx/Views/MtxView.xaml)
- [src/Modules/WpfApp4.Modules.Mtx/Views/MtxView.xaml.cs](../../../src/Modules/WpfApp4.Modules.Mtx/Views/MtxView.xaml.cs)
- [src/Modules/WpfApp4.Modules.Mtx/WpfApp4.Modules.Mtx.csproj](../../../src/Modules/WpfApp4.Modules.Mtx/WpfApp4.Modules.Mtx.csproj)
- [tests/Emulation/WpfApp4.Emu.Machines.Mtx.Tests/MtxMachineTests.cs](../../../tests/Emulation/WpfApp4.Emu.Machines.Mtx.Tests/MtxMachineTests.cs)
- [tests/Emulation/WpfApp4.Emu.Machines.Mtx.Tests/WpfApp4.Emu.Machines.Mtx.Tests.csproj](../../../tests/Emulation/WpfApp4.Emu.Machines.Mtx.Tests/WpfApp4.Emu.Machines.Mtx.Tests.csproj)
- [tests/Modules/WpfApp4.Modules.Mtx.Tests/MtxModuleTests.cs](../../../tests/Modules/WpfApp4.Modules.Mtx.Tests/MtxModuleTests.cs)
- [tests/Modules/WpfApp4.Modules.Mtx.Tests/WpfApp4.Modules.Mtx.Tests.csproj](../../../tests/Modules/WpfApp4.Modules.Mtx.Tests/WpfApp4.Modules.Mtx.Tests.csproj)

### BbcMicro

- [src/Emulation/WpfApp4.Emu.Machines.BbcMicro/BbcMicroBus.cs](../../../src/Emulation/WpfApp4.Emu.Machines.BbcMicro/BbcMicroBus.cs)
- [src/Emulation/WpfApp4.Emu.Machines.BbcMicro/BbcMicroMachine.cs](../../../src/Emulation/WpfApp4.Emu.Machines.BbcMicro/BbcMicroMachine.cs)
- [src/Emulation/WpfApp4.Emu.Machines.BbcMicro/BbcVideoUla.cs](../../../src/Emulation/WpfApp4.Emu.Machines.BbcMicro/BbcVideoUla.cs)
- [src/Emulation/WpfApp4.Emu.Machines.BbcMicro/WpfApp4.Emu.Machines.BbcMicro.csproj](../../../src/Emulation/WpfApp4.Emu.Machines.BbcMicro/WpfApp4.Emu.Machines.BbcMicro.csproj)
- [src/Modules/WpfApp4.Modules.BbcMicro/BbcMicroModule.cs](../../../src/Modules/WpfApp4.Modules.BbcMicro/BbcMicroModule.cs)
- [src/Modules/WpfApp4.Modules.BbcMicro/Resources/BbcMicroBadge.xaml](../../../src/Modules/WpfApp4.Modules.BbcMicro/Resources/BbcMicroBadge.xaml)
- [src/Modules/WpfApp4.Modules.BbcMicro/Resources/BbcMicroTemplates.xaml](../../../src/Modules/WpfApp4.Modules.BbcMicro/Resources/BbcMicroTemplates.xaml)
- [src/Modules/WpfApp4.Modules.BbcMicro/Services/BbcMicroEmulatorSession.cs](../../../src/Modules/WpfApp4.Modules.BbcMicro/Services/BbcMicroEmulatorSession.cs)
- [src/Modules/WpfApp4.Modules.BbcMicro/ViewModels/BbcMicroViewModel.cs](../../../src/Modules/WpfApp4.Modules.BbcMicro/ViewModels/BbcMicroViewModel.cs)
- [src/Modules/WpfApp4.Modules.BbcMicro/Views/BbcMicroView.xaml](../../../src/Modules/WpfApp4.Modules.BbcMicro/Views/BbcMicroView.xaml)
- [src/Modules/WpfApp4.Modules.BbcMicro/Views/BbcMicroView.xaml.cs](../../../src/Modules/WpfApp4.Modules.BbcMicro/Views/BbcMicroView.xaml.cs)
- [src/Modules/WpfApp4.Modules.BbcMicro/WpfApp4.Modules.BbcMicro.csproj](../../../src/Modules/WpfApp4.Modules.BbcMicro/WpfApp4.Modules.BbcMicro.csproj)
- [tests/Emulation/WpfApp4.Emu.Machines.BbcMicro.Tests/BbcMicroMachineTests.cs](../../../tests/Emulation/WpfApp4.Emu.Machines.BbcMicro.Tests/BbcMicroMachineTests.cs)
- [tests/Emulation/WpfApp4.Emu.Machines.BbcMicro.Tests/WpfApp4.Emu.Machines.BbcMicro.Tests.csproj](../../../tests/Emulation/WpfApp4.Emu.Machines.BbcMicro.Tests/WpfApp4.Emu.Machines.BbcMicro.Tests.csproj)
- [tests/Modules/WpfApp4.Modules.BbcMicro.Tests/BbcMicroModuleTests.cs](../../../tests/Modules/WpfApp4.Modules.BbcMicro.Tests/BbcMicroModuleTests.cs)
- [tests/Modules/WpfApp4.Modules.BbcMicro.Tests/WpfApp4.Modules.BbcMicro.Tests.csproj](../../../tests/Modules/WpfApp4.Modules.BbcMicro.Tests/WpfApp4.Modules.BbcMicro.Tests.csproj)

### Oric

- [src/Emulation/WpfApp4.Emu.Machines.Oric/OricBus.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Oric/OricBus.cs)
- [src/Emulation/WpfApp4.Emu.Machines.Oric/OricMachine.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Oric/OricMachine.cs)
- [src/Emulation/WpfApp4.Emu.Machines.Oric/OricMedia.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Oric/OricMedia.cs)
- [src/Emulation/WpfApp4.Emu.Machines.Oric/OricUla.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Oric/OricUla.cs)
- [src/Emulation/WpfApp4.Emu.Machines.Oric/WpfApp4.Emu.Machines.Oric.csproj](../../../src/Emulation/WpfApp4.Emu.Machines.Oric/WpfApp4.Emu.Machines.Oric.csproj)
- [src/Modules/WpfApp4.Modules.Oric/OricModule.cs](../../../src/Modules/WpfApp4.Modules.Oric/OricModule.cs)
- [src/Modules/WpfApp4.Modules.Oric/Resources/OricBadge.xaml](../../../src/Modules/WpfApp4.Modules.Oric/Resources/OricBadge.xaml)
- [src/Modules/WpfApp4.Modules.Oric/Resources/OricTemplates.xaml](../../../src/Modules/WpfApp4.Modules.Oric/Resources/OricTemplates.xaml)
- [src/Modules/WpfApp4.Modules.Oric/Services/OricEmulatorSession.cs](../../../src/Modules/WpfApp4.Modules.Oric/Services/OricEmulatorSession.cs)
- [src/Modules/WpfApp4.Modules.Oric/ViewModels/OricViewModel.cs](../../../src/Modules/WpfApp4.Modules.Oric/ViewModels/OricViewModel.cs)
- [src/Modules/WpfApp4.Modules.Oric/Views/OricView.xaml](../../../src/Modules/WpfApp4.Modules.Oric/Views/OricView.xaml)
- [src/Modules/WpfApp4.Modules.Oric/Views/OricView.xaml.cs](../../../src/Modules/WpfApp4.Modules.Oric/Views/OricView.xaml.cs)
- [src/Modules/WpfApp4.Modules.Oric/WpfApp4.Modules.Oric.csproj](../../../src/Modules/WpfApp4.Modules.Oric/WpfApp4.Modules.Oric.csproj)
- [tests/Emulation/WpfApp4.Emu.Machines.Oric.Tests/OricMachineTests.cs](../../../tests/Emulation/WpfApp4.Emu.Machines.Oric.Tests/OricMachineTests.cs)
- [tests/Emulation/WpfApp4.Emu.Machines.Oric.Tests/WpfApp4.Emu.Machines.Oric.Tests.csproj](../../../tests/Emulation/WpfApp4.Emu.Machines.Oric.Tests/WpfApp4.Emu.Machines.Oric.Tests.csproj)
- [tests/Modules/WpfApp4.Modules.Oric.Tests/OricModuleTests.cs](../../../tests/Modules/WpfApp4.Modules.Oric.Tests/OricModuleTests.cs)
- [tests/Modules/WpfApp4.Modules.Oric.Tests/WpfApp4.Modules.Oric.Tests.csproj](../../../tests/Modules/WpfApp4.Modules.Oric.Tests/WpfApp4.Modules.Oric.Tests.csproj)

### CoCo

- [src/Emulation/WpfApp4.Emu.Machines.CoCo/CoCoBus.cs](../../../src/Emulation/WpfApp4.Emu.Machines.CoCo/CoCoBus.cs)
- [src/Emulation/WpfApp4.Emu.Machines.CoCo/CoCoKeyboardMapper.cs](../../../src/Emulation/WpfApp4.Emu.Machines.CoCo/CoCoKeyboardMapper.cs)
- [src/Emulation/WpfApp4.Emu.Machines.CoCo/CoCoMachine.cs](../../../src/Emulation/WpfApp4.Emu.Machines.CoCo/CoCoMachine.cs)
- [src/Emulation/WpfApp4.Emu.Machines.CoCo/Mc6847Vdg.cs](../../../src/Emulation/WpfApp4.Emu.Machines.CoCo/Mc6847Vdg.cs)
- [src/Emulation/WpfApp4.Emu.Machines.CoCo/WpfApp4.Emu.Machines.CoCo.csproj](../../../src/Emulation/WpfApp4.Emu.Machines.CoCo/WpfApp4.Emu.Machines.CoCo.csproj)
- [src/Modules/WpfApp4.Modules.CoCo/CoCoModule.cs](../../../src/Modules/WpfApp4.Modules.CoCo/CoCoModule.cs)
- [src/Modules/WpfApp4.Modules.CoCo/CoCoViewModel.cs](../../../src/Modules/WpfApp4.Modules.CoCo/CoCoViewModel.cs)
- [src/Modules/WpfApp4.Modules.CoCo/Resources/CoCoBadge.xaml](../../../src/Modules/WpfApp4.Modules.CoCo/Resources/CoCoBadge.xaml)
- [src/Modules/WpfApp4.Modules.CoCo/Resources/CoCoTemplates.xaml](../../../src/Modules/WpfApp4.Modules.CoCo/Resources/CoCoTemplates.xaml)
- [src/Modules/WpfApp4.Modules.CoCo/Services/CoCoEmulatorSession.cs](../../../src/Modules/WpfApp4.Modules.CoCo/Services/CoCoEmulatorSession.cs)
- [src/Modules/WpfApp4.Modules.CoCo/Views/CoCoView.xaml](../../../src/Modules/WpfApp4.Modules.CoCo/Views/CoCoView.xaml)
- [src/Modules/WpfApp4.Modules.CoCo/Views/CoCoView.xaml.cs](../../../src/Modules/WpfApp4.Modules.CoCo/Views/CoCoView.xaml.cs)
- [src/Modules/WpfApp4.Modules.CoCo/WpfApp4.Modules.CoCo.csproj](../../../src/Modules/WpfApp4.Modules.CoCo/WpfApp4.Modules.CoCo.csproj)
- [tests/Emulation/WpfApp4.Emu.Machines.CoCo.Tests/CoCoMachineTests.cs](../../../tests/Emulation/WpfApp4.Emu.Machines.CoCo.Tests/CoCoMachineTests.cs)
- [tests/Emulation/WpfApp4.Emu.Machines.CoCo.Tests/WpfApp4.Emu.Machines.CoCo.Tests.csproj](../../../tests/Emulation/WpfApp4.Emu.Machines.CoCo.Tests/WpfApp4.Emu.Machines.CoCo.Tests.csproj)
- [tests/Modules/WpfApp4.Modules.CoCo.Tests/CoCoModuleTests.cs](../../../tests/Modules/WpfApp4.Modules.CoCo.Tests/CoCoModuleTests.cs)
- [tests/Modules/WpfApp4.Modules.CoCo.Tests/WpfApp4.Modules.CoCo.Tests.csproj](../../../tests/Modules/WpfApp4.Modules.CoCo.Tests/WpfApp4.Modules.CoCo.Tests.csproj)

### Wspólne urządzenia i transport


#### src/Emulation/WpfApp4.Emu.Devices.Printers

- [src/Emulation/WpfApp4.Emu.Devices.Printers/Fx80Parser.cs](../../../src/Emulation/WpfApp4.Emu.Devices.Printers/Fx80Parser.cs)
- [src/Emulation/WpfApp4.Emu.Devices.Printers/IecPrinter.cs](../../../src/Emulation/WpfApp4.Emu.Devices.Printers/IecPrinter.cs)
- [src/Emulation/WpfApp4.Emu.Devices.Printers/Interpreter.cs](../../../src/Emulation/WpfApp4.Emu.Devices.Printers/Interpreter.cs)
- [src/Emulation/WpfApp4.Emu.Devices.Printers/Models.cs](../../../src/Emulation/WpfApp4.Emu.Devices.Printers/Models.cs)
- [src/Emulation/WpfApp4.Emu.Devices.Printers/Mps803Parser.cs](../../../src/Emulation/WpfApp4.Emu.Devices.Printers/Mps803Parser.cs)
- [src/Emulation/WpfApp4.Emu.Devices.Printers/Nl10Parser.cs](../../../src/Emulation/WpfApp4.Emu.Devices.Printers/Nl10Parser.cs)
- [src/Emulation/WpfApp4.Emu.Devices.Printers/PageBitmap.cs](../../../src/Emulation/WpfApp4.Emu.Devices.Printers/PageBitmap.cs)
- [src/Emulation/WpfApp4.Emu.Devices.Printers/Plotter1520.cs](../../../src/Emulation/WpfApp4.Emu.Devices.Printers/Plotter1520.cs)
- [src/Emulation/WpfApp4.Emu.Devices.Printers/PrintCapture.cs](../../../src/Emulation/WpfApp4.Emu.Devices.Printers/PrintCapture.cs)
- [src/Emulation/WpfApp4.Emu.Devices.Printers/PrinterHost.cs](../../../src/Emulation/WpfApp4.Emu.Devices.Printers/PrinterHost.cs)
- [src/Emulation/WpfApp4.Emu.Devices.Printers/PrinterProfiles.cs](../../../src/Emulation/WpfApp4.Emu.Devices.Printers/PrinterProfiles.cs)
- [src/Emulation/WpfApp4.Emu.Devices.Printers/PrinterSession.cs](../../../src/Emulation/WpfApp4.Emu.Devices.Printers/PrinterSession.cs)
- [src/Emulation/WpfApp4.Emu.Devices.Printers/PrintInputFilters.cs](../../../src/Emulation/WpfApp4.Emu.Devices.Printers/PrintInputFilters.cs)
- [src/Emulation/WpfApp4.Emu.Devices.Printers/PrintoutPages.cs](../../../src/Emulation/WpfApp4.Emu.Devices.Printers/PrintoutPages.cs)
- [src/Emulation/WpfApp4.Emu.Devices.Printers/WpfApp4.Emu.Devices.Printers.csproj](../../../src/Emulation/WpfApp4.Emu.Devices.Printers/WpfApp4.Emu.Devices.Printers.csproj)

#### src/Emulation/WpfApp4.Emu.Devices.WesternDigital

- [src/Emulation/WpfApp4.Emu.Devices.WesternDigital/Fdc/Wd1793.cs](../../../src/Emulation/WpfApp4.Emu.Devices.WesternDigital/Fdc/Wd1793.cs)
- [src/Emulation/WpfApp4.Emu.Devices.WesternDigital/WpfApp4.Emu.Devices.WesternDigital.csproj](../../../src/Emulation/WpfApp4.Emu.Devices.WesternDigital/WpfApp4.Emu.Devices.WesternDigital.csproj)

#### src/Emulation/WpfApp4.Emu.Devices.Floppy

- [src/Emulation/WpfApp4.Emu.Devices.Floppy/Fdc/FloppyDrive.cs](../../../src/Emulation/WpfApp4.Emu.Devices.Floppy/Fdc/FloppyDrive.cs)
- [src/Emulation/WpfApp4.Emu.Devices.Floppy/Fdc/IDiskImage.cs](../../../src/Emulation/WpfApp4.Emu.Devices.Floppy/Fdc/IDiskImage.cs)
- [src/Emulation/WpfApp4.Emu.Devices.Floppy/Fdc/RawDiskImage.cs](../../../src/Emulation/WpfApp4.Emu.Devices.Floppy/Fdc/RawDiskImage.cs)
- [src/Emulation/WpfApp4.Emu.Devices.Floppy/WpfApp4.Emu.Devices.Floppy.csproj](../../../src/Emulation/WpfApp4.Emu.Devices.Floppy/WpfApp4.Emu.Devices.Floppy.csproj)

#### src/Emulation/WpfApp4.Emu.Devices.Nec

- [src/Emulation/WpfApp4.Emu.Devices.Nec/Fdc/DskImage.cs](../../../src/Emulation/WpfApp4.Emu.Devices.Nec/Fdc/DskImage.cs)
- [src/Emulation/WpfApp4.Emu.Devices.Nec/Fdc/Fdc765.cs](../../../src/Emulation/WpfApp4.Emu.Devices.Nec/Fdc/Fdc765.cs)
- [src/Emulation/WpfApp4.Emu.Devices.Nec/Fdc/Fdc765State.cs](../../../src/Emulation/WpfApp4.Emu.Devices.Nec/Fdc/Fdc765State.cs)
- [src/Emulation/WpfApp4.Emu.Devices.Nec/WpfApp4.Emu.Devices.Nec.csproj](../../../src/Emulation/WpfApp4.Emu.Devices.Nec/WpfApp4.Emu.Devices.Nec.csproj)

#### src/Emulation/WpfApp4.Emu.Devices.Zilog

- [src/Emulation/WpfApp4.Emu.Devices.Zilog/WpfApp4.Emu.Devices.Zilog.csproj](../../../src/Emulation/WpfApp4.Emu.Devices.Zilog/WpfApp4.Emu.Devices.Zilog.csproj)
- [src/Emulation/WpfApp4.Emu.Devices.Zilog/Z80Pio.cs](../../../src/Emulation/WpfApp4.Emu.Devices.Zilog/Z80Pio.cs)
- [src/Emulation/WpfApp4.Emu.Devices.Zilog/Z80Sio.cs](../../../src/Emulation/WpfApp4.Emu.Devices.Zilog/Z80Sio.cs)

#### src/Emulation/WpfApp4.Emu.Abstractions/Serial

- [src/Emulation/WpfApp4.Emu.Abstractions/Serial/IConsoleEndpoint.cs](../../../src/Emulation/WpfApp4.Emu.Abstractions/Serial/IConsoleEndpoint.cs)
- [src/Emulation/WpfApp4.Emu.Abstractions/Serial/SerialFrameCodec.cs](../../../src/Emulation/WpfApp4.Emu.Abstractions/Serial/SerialFrameCodec.cs)
- [src/Emulation/WpfApp4.Emu.Abstractions/Serial/SerialHostEndpoint.cs](../../../src/Emulation/WpfApp4.Emu.Abstractions/Serial/SerialHostEndpoint.cs)
- [src/Emulation/WpfApp4.Emu.Abstractions/Serial/SerialLine.cs](../../../src/Emulation/WpfApp4.Emu.Abstractions/Serial/SerialLine.cs)
- [src/Emulation/WpfApp4.Emu.Abstractions/Serial/SerialLineUart.cs](../../../src/Emulation/WpfApp4.Emu.Abstractions/Serial/SerialLineUart.cs)

#### src/Modules/WpfApp4.Modules.SerialDevices

- [src/Modules/WpfApp4.Modules.SerialDevices/BbsPeripheral.cs](../../../src/Modules/WpfApp4.Modules.SerialDevices/BbsPeripheral.cs)
- [src/Modules/WpfApp4.Modules.SerialDevices/FileSerialPeripheral.cs](../../../src/Modules/WpfApp4.Modules.SerialDevices/FileSerialPeripheral.cs)
- [src/Modules/WpfApp4.Modules.SerialDevices/ModemPeripheral.cs](../../../src/Modules/WpfApp4.Modules.SerialDevices/ModemPeripheral.cs)
- [src/Modules/WpfApp4.Modules.SerialDevices/SerialDevicesModule.cs](../../../src/Modules/WpfApp4.Modules.SerialDevices/SerialDevicesModule.cs)
- [src/Modules/WpfApp4.Modules.SerialDevices/SimplePeripherals.cs](../../../src/Modules/WpfApp4.Modules.SerialDevices/SimplePeripherals.cs)
- [src/Modules/WpfApp4.Modules.SerialDevices/WpfApp4.Modules.SerialDevices.csproj](../../../src/Modules/WpfApp4.Modules.SerialDevices/WpfApp4.Modules.SerialDevices.csproj)

#### src/WpfApp4.Abstractions/Services/Expansions

- [src/WpfApp4.Abstractions/Services/Expansions/ExpansionDefinition.cs](../../../src/WpfApp4.Abstractions/Services/Expansions/ExpansionDefinition.cs)
- [src/WpfApp4.Abstractions/Services/Expansions/ExpansionInfo.cs](../../../src/WpfApp4.Abstractions/Services/Expansions/ExpansionInfo.cs)
- [src/WpfApp4.Abstractions/Services/Expansions/ExpansionSet.cs](../../../src/WpfApp4.Abstractions/Services/Expansions/ExpansionSet.cs)

### Kontrakty, UI i MCP

- [src/WpfApp4.Abstractions/Services/IEmulatorRuntimeController.cs](../../../src/WpfApp4.Abstractions/Services/IEmulatorRuntimeController.cs)
- [src/WpfApp4.Abstractions/Services/EmulatorExtensionContracts.cs](../../../src/WpfApp4.Abstractions/Services/EmulatorExtensionContracts.cs)
- [src/WpfApp4.Abstractions/Services/SerialContracts.cs](../../../src/WpfApp4.Abstractions/Services/SerialContracts.cs)
- [src/WpfApp4.Abstractions/Services/MediaLocks.cs](../../../src/WpfApp4.Abstractions/Services/MediaLocks.cs)
- [src/Emulation/WpfApp4.Emu.Abstractions/MediaFileVersion.cs](../../../src/Emulation/WpfApp4.Emu.Abstractions/MediaFileVersion.cs)
- [src/WpfApp4.Abstractions/ViewModels/RasterMachineViewModel.cs](../../../src/WpfApp4.Abstractions/ViewModels/RasterMachineViewModel.cs)
- [src/WpfApp4.Abstractions/ViewModels/PrinterPanelViewModel.cs](../../../src/WpfApp4.Abstractions/ViewModels/PrinterPanelViewModel.cs)
- [src/WpfApp4.Abstractions/ViewModels/PrintoutPreviewViewModel.cs](../../../src/WpfApp4.Abstractions/ViewModels/PrintoutPreviewViewModel.cs)
- [src/WpfApp4.Abstractions/ViewModels/SerialPortViewModel.cs](../../../src/WpfApp4.Abstractions/ViewModels/SerialPortViewModel.cs)
- [src/WpfApp4.Abstractions/ViewModels/PrinterExpansionViewModel.cs](../../../src/WpfApp4.Abstractions/ViewModels/PrinterExpansionViewModel.cs)
- [src/WpfApp4.Abstractions/Controls/DriveTile.cs](../../../src/WpfApp4.Abstractions/Controls/DriveTile.cs)
- [src/WpfApp4.Abstractions/Services/MachineInstances.cs](../../../src/WpfApp4.Abstractions/Services/MachineInstances.cs)
- [src/WpfApp4/Services/Mcp/McpServerHostedService.cs](../../../src/WpfApp4/Services/Mcp/McpServerHostedService.cs)
- [src/WpfApp4/appsettings.json](../../../src/WpfApp4/appsettings.json)
- [src/WpfApp4/WpfApp4.csproj](../../../src/WpfApp4/WpfApp4.csproj)
- [src/WpfApp4/Resources/Strings.resx](../../../src/WpfApp4/Resources/Strings.resx)
- [src/WpfApp4/Resources/Strings.pl.resx](../../../src/WpfApp4/Resources/Strings.pl.resx)
- [docs/emulation/machine-capabilities-checklist.json](../../../docs/emulation/machine-capabilities-checklist.json)
- [docs/emulation/machines-roadmap.md](../../../docs/emulation/machines-roadmap.md)
- [docs/mcp-coverage.md](../../../docs/mcp-coverage.md)
- [scripts/emulation-checklist.ps1](../../../scripts/emulation-checklist.ps1)

### Układy wejścia i wyjścia oraz testy wspólne

- [src/Emulation/WpfApp4.Emu.Abstractions/Chips/Ppi8255.cs](../../../src/Emulation/WpfApp4.Emu.Abstractions/Chips/Ppi8255.cs)
- [src/Emulation/WpfApp4.Emu.Devices.MosTechnology/Via6522/Via6522.cs](../../../src/Emulation/WpfApp4.Emu.Devices.MosTechnology/Via6522/Via6522.cs)
- [src/Emulation/WpfApp4.Emu.Devices.MosTechnology/Via6522/Via6522State.cs](../../../src/Emulation/WpfApp4.Emu.Devices.MosTechnology/Via6522/Via6522State.cs)
- [src/Emulation/WpfApp4.Emu.Devices.Motorola/Pia/Pia6820.cs](../../../src/Emulation/WpfApp4.Emu.Devices.Motorola/Pia/Pia6820.cs)
- [tests/Emulation/WpfApp4.Emu.Abstractions.Tests/MediaFileVersionTests.cs](../../../tests/Emulation/WpfApp4.Emu.Abstractions.Tests/MediaFileVersionTests.cs)
- [tests/Emulation/WpfApp4.Emu.Devices.Printers.Tests/PrinterHostTests.cs](../../../tests/Emulation/WpfApp4.Emu.Devices.Printers.Tests/PrinterHostTests.cs)
- [tests/Modules/WpfApp4.Modules.SerialDevices.Tests/FileSerialPeripheralTests.cs](../../../tests/Modules/WpfApp4.Modules.SerialDevices.Tests/FileSerialPeripheralTests.cs)
- [tests/Modules/WpfApp4.Modules.SerialDevices.Tests/SerialDevicesTests.cs](../../../tests/Modules/WpfApp4.Modules.SerialDevices.Tests/SerialDevicesTests.cs)
- [tests/Modules/WpfApp4.Modules.SerialDevices.Tests/SerialLineTests.cs](../../../tests/Modules/WpfApp4.Modules.SerialDevices.Tests/SerialLineTests.cs)
- [tests/WpfApp4.Abstractions.Tests/ExpansionSetTests.cs](../../../tests/WpfApp4.Abstractions.Tests/ExpansionSetTests.cs)
- [tests/WpfApp4.Abstractions.Tests/SerialPortViewModelTests.cs](../../../tests/WpfApp4.Abstractions.Tests/SerialPortViewModelTests.cs)
- [tests/WpfApp4.Tests/MediaLocksTests.cs](../../../tests/WpfApp4.Tests/MediaLocksTests.cs)
- [tests/WpfApp4.Tests/McpServerTests.cs](../../../tests/WpfApp4.Tests/McpServerTests.cs)
- [tests/WpfApp4.Tests/EmulationChecklistTests.cs](../../../tests/WpfApp4.Tests/EmulationChecklistTests.cs)
- [docs/emulation/printers.md](../../../docs/emulation/printers.md)
- [docs/emulation/printers-evidence.md](../../../docs/emulation/printers-evidence.md)
- [docs/emulation/serial-bbs.md](../../../docs/emulation/serial-bbs.md)
- [docs/emulation/specs/2026-11-29-rs232-hardware-design.md](../../../docs/emulation/specs/2026-11-29-rs232-hardware-design.md)
- [docs/emulation/specs/2026-12-02-declarative-extensions-design.md](../../../docs/emulation/specs/2026-12-02-declarative-extensions-design.md)

### Źródła sprzętowe sprawdzone przy przeglądzie

- [Opis sprzętu Acorn Atom](https://www.vintagecomputer.net/fjkraan/comp/atom/functech.html)
- [Opis połączeń BBC Micro](https://ftp.nvg.ntnu.no/pub/bbc/doc/A%20Hardware%20Guide%20for%20the%20BBC%20Microcomputer/bbc_hw_03.htm)
- [Podręcznik techniczny CoCo](https://coco3.org/CoCo/Documents/TechnicalReference.pdf)
