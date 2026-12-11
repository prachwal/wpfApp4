# Deklaratywne rozszerzenia maszyn — projekt

Status: **projekt, nic nie zaimplementowano**. Cel: jedna deklaracja na urządzenie (drukarka, karta sieciowa, napęd,
interfejs, pamięć) zamiast ręcznie kopiowanej obsługi. Numery linii sprawdzone na `a968680`.

## 1. Problem i co dokładnie da się wyprowadzić

Dziś każde rozszerzenie jest opisane w kilku miejscach naraz. Przykład WiC64 w C64: właściwość `IsWiC64Attached`,
`CanAttachWiC64`, wpis w `Expansions`, wpis w `CopyExpansionIds`, gałąź w `SetExpansionAttached`
(`EmulatorViewModel.cs:142-180`, `257-277`), rekord i interfejs stanu (`EmulatorExtensionContracts.cs:128-134`),
pole `wiC64` w odpowiedzi MCP (`McpServerHostedService.cs:774`), fragment opisu `expansionId` (`:524`), test opisu
(`McpServerTests.cs:223-236`), resx, karta XAML, `docs/emulation/*.md` i wpis w checkliście. ZX ma sześć urządzeń
w jednym `switch` (`ZxSpectrumViewModel.cs:556-646`), TRS-80 buduje listę w pętli (`Trs80ViewModel.cs:92-130`).

Kontrakty są już ogólne: `EmulatorExpansion` (`EmulatorExtensionContracts.cs:65`),
`IEmulatorExpansionController` (`:71-77`), `IEmulatorCopyExpansions` (`:84-87`). Ogólne są też MCP
`set_expansion` (`McpServerHostedService.cs:998-1012`), lista `expansions` w odpowiedzi (`:778`) oraz zapis
(`MachineInstances.cs:245-256`) i odtwarzanie (`:167-174`). Powtarza się więc warstwa *pomiędzy*: lista, dyspozytor,
identyfikatory kopii, opis MCP i dokumentacja.

| # | Miejsce pisane dziś ręcznie | Po zmianie | Dlaczego |
|---|---|---|---|
| 1 | `VM.Expansions` (lista `EmulatorExpansion`) | **wyprowadzone** z `ExpansionSet` | czyste mapowanie deklaracji |
| 2 | `VM.SetExpansionAttached` (switch po id) | **wyprowadzone** (dyspozytor); zostaje jedna lambda „podłącz” na urządzenie | samo podłączenie to logika maszyny |
| 3 | `VM.CopyExpansionIds` | **wyprowadzone** z `Scope == Copy` | |
| 4 | `OnPropertyChanged(nameof(Expansions))` po zmianie przez MCP | **wyprowadzone** (callback `changed` w `ExpansionSet`) | zmiany z własnych checkboxów VM nadal zgłasza sam |
| 5 | `MachineSetting.Expansions` (`UserSettings.cs:7`) | bez zmian: format i id te same | już ogólne |
| 6 | MCP `set_expansion`, lista `expansions` | bez zmian | już ogólne |
| 7 | Opis `expansionId` w MCP (`:524`) | **wyprowadzony** z katalogu dla przeniesionych maszyn; uwagi przekrojowe w `McpNote` | |
| 8 | Pola stanu `wiC64`/`rrNet`/`fujiNet`/`spectranet` (`:774-777`) | **ręczne**, bez zmian | zgodność wstecz klientów MCP; nowe urządzenia patrz §4 |
| 9 | `PrinterSaveMachineIds` (`:32`) | **ręczne** | Kaypro ma drukarkę stałą, nie rozszerzenie, więc katalog jej nie zna |
| 10 | Asercje opisu w `McpServerTests` | **zastąpione** testem katalogu na prawdziwych modułach | |
| 11 | Wpisy resx | **ręczne**, ale sprawdzane testem (klucz istnieje w obu plikach) | tłumaczenie robi człowiek |
| 12 | Karty i checkboxy XAML | **ręczne** | układy są różne, a `AutomationId` używa automatyzacja MCP (np. `ZxSpectranetNmiButton`) |
| 13 | `docs/emulation/*.md` | **ręczne** | opis sprzętu wymaga źródeł |
| 14 | Checklista JSON | **lista id wyprowadzona i pilnowana testem** (nowe pole `expansions`) | |
| 15 | Podłączenie do magistrali w sesji/maszynie | **ręczne** | to jest właściwa emulacja |
| 16 | Hydraulika drukarek (`*.Printer.cs` ~37 linii na maszynę, przekazania w VM) | **ręczne w tym planie**; etap następny w §5 | wymaga zmiany granic ALC |
| 17 | Moduł w 3 miejscach `WpfApp4.csproj` (`:50`, `:125`, `:166/187`) | opcjonalnie glob (zadanie 12) | dotyczy dodawania maszyn |

## 2. Mechanizm — rekomendacja

**Rekomendacja: statyczna tablica deklaracji w module (rekordy z delegatami) + metadane rejestrowane w DI jako
kolekcja `ExpansionInfo`.** Bez atrybutów i bez generatora Roslyn.

- Każdy moduł ma jedną klasę `<Maszyna>Expansions` z tablicą `ExpansionDefinition<TViewModel>`. VM buduje z niej
  `ExpansionSet` i ma trzy jednolinijkowe składowe interfejsu. Wzorzec już istnieje: tablica
  `(Id, Block, NameKey)` w `Vic20ViewModel.cs:15-21` i `69-78`.
- Moduł rejestruje same metadane: `services.AddExpansions(MsxExpansions.All)`, które dodaje singletony
  `ExpansionInfo`. Tak samo działa `ISerialPeripheralFactory` (`SerialContracts.cs:68-76`, kolekcja w DI).
  Host (MCP, testy) czyta `IEnumerable<ExpansionInfo>` bez instancji maszyny. To jedyny kanał, bo host nie widzi
  typów modułów (`ReferenceOutputAssembly=false`, `WpfApp4.csproj:50`).

Ocena względem ograniczeń:

- **Typy między ALC.** `ModuleAssemblyLoadContext.cs:9-25` współdzieli tylko `WpfApp4.Abstractions` i
  `WpfApp4.Emu.Abstractions`. `WpfApp4.Emu.Devices.Printers` (`PrinterTransport`, `PrinterProfile`) ładuje się
  osobno w każdym module. Dlatego `ExpansionInfo` i `ExpansionBus` leżą w `WpfApp4.Abstractions` i mają tylko typy
  proste. Zamknięty typ generyczny `ExpansionDefinition<MsxViewModel>` żyje wyłącznie w ALC modułu i **nie** trafia do
  DI. Host widzi tylko `ExpansionInfo`. Nie wolno używać `PrinterTransport` w kontrakcie, stąd osobny enum.
- **Rozwiązywanie scoped przez `MachineInstances`.** Deklaracje nie przechwytują `this` ani sesji. Delegaty dostają
  hosta (VM) jako parametr, więc jedna statyczna tablica obsługuje wszystkie kopie (`vic20`, `vic20-2`). DI dostaje
  tylko singletony metadanych, a VM i sesja zostają scoped (`MsxModule.cs:25-27`).
- **Zero code-behind i szablony WPF.** Plan nie zmienia XAML. `ExpansionSet` nie jest kontrolką.
- **`[LoggerMessage]`.** `ExpansionSet` nic nie loguje; odmowy loguje już MCP.
- **Lokalizacja tylko w resx.** `NameKey` i `UnavailableReasonKey` to klucze resx. Nazwy własne produktów (Kempston,
  WiC64, Epson FX-80) zostają literałami jak dziś (`PrinterProfiles`, `ZxSpectrumViewModel.cs:558`).
- **0 ostrzeżeń.** Brak statycznych składowych w typach generycznych (CA1000), rekordy z `Func<>`, `ThrowIfNull` w
  publicznych metodach.
- **Testowalność.** `ExpansionSet` to czysta klasa testowana fałszywym hostem. Katalog sprawdza test na prawdziwych
  modułach, tak jak robi to `EmulationChecklistTests.cs:19-41`.
- **Wierność sprzętu.** Deklaracja nie modeluje sprzętu. `Bus` służy tylko do opisu w MCP i dokumentacji.
  Dekodowanie, aktywne poziomy i dziwactwa zostają w kodzie urządzenia i w jego testach.

Odrzucone:

- **Atrybuty + refleksja.** Reguła dostępności zależy od stanu („model ma AY”, „brak ROM-u”, „Interface 1 wyklucza
  Spectranet”), a atrybut przyjmuje tylko stałe. Do tego musiałbym powielić skanowanie z `ModuleLoader`, a listy
  drukarek z `PrinterProfiles` i tak powstają w kodzie.
- **Generator Roslyn.** Oszczędziłby te same trzy linie w VM. Kosztowałby nowy projekt analizatora (netstandard2.0,
  wersje w CPM, polityka 0 ostrzeżeń) i nie pomaga hostowi: wygenerowany kod nadal żyje w ALC modułu. Wrócić do
  tematu dopiero przy hydraulice drukarek, jeśli kompozycja z §5 zawiedzie.
- **Istniejący `WpfApp4.Emu.Abstractions/Configuration`** (`IHardwareTile`, `IConfigurableTile`, `ResourceClaim`,
  `IDeviceConfigStore`; `DeviceConfiguration.cs:64-147`) oraz `IMachineFamily` (`Emu.Machines.C64/Contracts`). Nie
  mają żadnego użycia poza sobą. Zostały pomyślane dla kafelków PC/ISA (IRQ, DMA, porty, pola `int`), mają
  `Caption` jako tekst zamiast klucza resx i własny format zapisu (`IHardwareTileState`). Oparcie się na nich
  oznaczałoby drugi format ustawień i ryzyko zgodności. Decyzja: **nie budować na nich** (patrz §7, decyzja 3).

### Decyzje szczegółowe

| Pytanie | Decyzja |
|---|---|
| id | `ExpansionInfo.Id`, małe litery `[a-z0-9-]+`, unikalne w obrębie maszyny; identyczne z dzisiejszymi |
| nazwa | `Name` (literał nazwy własnej) albo `NameKey` (resx), gdy nazwę trzeba tłumaczyć; dynamiczna nazwa (TRS-80: dyskietka w napędzie) przez opcjonalny `DisplayName` |
| maszyny / profile | `MachineId` = `IEmulatorRuntimeController.MachineId` (`c64`, nie `emulator`). Zgodność z modelem to stan, więc wyraża ją `UnavailableReasonKey(host)`; bez osobnej listy profili |
| magistrala | `ExpansionBus` (enum w Abstractions) wyłącznie do opisu |
| reset | `ResetsMachine`: metadane do opisu MCP i dokumentacji. Sam reset nadal wykonuje lambda podłączenia (Spectranet `ZxSpectrumViewModel.cs:730`, Melodik `:938`, także Kempston `:963`, czyli inaczej, niż zakładał wstępny przegląd) |
| dostępność i powód | `Func<THost,string?> UnavailableReasonKey`: null oznacza dostępne. `ExpansionSet` odmawia (`false`) bez wołania settera, jak `case X when CanAttachX` w ZX |
| trwałość | `ExpansionScope.Copy` → trafia do `CopyExpansionIds` i do `MachineSetting.Expansions`. `MachineType` → VM zapisuje sam pod dotychczasowymi kluczami `MachineProfiles` (`zxspectrum.kempston`, `ZxSpectrumViewModel.cs:945-966`) |
| stan w MCP | istniejące pola bez zmian. Nowe urządzenia dostaną później opcjonalny delegat `Status` i addytywne pole `expansions[].status` (zgodne wstecz); nie teraz (YAGNI) |
| podłączanie | lambda `SetAttached(host, bool)` woła istniejące API sesji. Bez interfejsu na obiekcie urządzenia: urządzenia żyją w per-ALC `Emu.*`, nie znają VM ani zapisu i bywają odtwarzane przy przebudowie maszyny (C64 `serial_interface`), więc referencja w deklaracji by się zestarzała. Dla rodzin z tym samym API (drukarki) jest mały interfejs hosta `IPrinterExpansionHost` |

## 3. Szkice typów

`src/WpfApp4.Abstractions/Services/Expansions/ExpansionInfo.cs` (współdzielone między ALC):

```csharp
namespace WpfApp4.Services;

public enum ExpansionScope { Copy, MachineType }

public enum ExpansionBus { ExpansionPort, Centronics, Iec, Ieee488, Sio, UserPort, JoystickPort, Memory, Disk, Network, Internal }

/// <summary>What the host may know about a device without a running machine: MCP descriptions, docs, tests.</summary>
public sealed record ExpansionInfo(
    string MachineId,        // IEmulatorRuntimeController.MachineId
    string Id,               // persisted in settings.json and used as MCP expansionId; never rename
    string Name,             // proper product name, shown when NameKey is null
    ExpansionBus Bus,
    ExpansionScope Scope = ExpansionScope.Copy,
    bool ResetsMachine = false,
    string? NameKey = null,  // resx key when the name needs translating
    string? McpNote = null); // one English clause for the set_expansion description
```

`src/WpfApp4.Abstractions/Services/Expansions/ExpansionDefinition.cs`:

```csharp
namespace WpfApp4.Services;

/// <summary>One device of one machine. Delegates get the view model; never capture it, the array is static.</summary>
public sealed record ExpansionDefinition<THost>(
    ExpansionInfo Info,
    Func<THost, bool> IsAttached,
    Func<THost, bool, bool> SetAttached,
    Func<THost, string?>? UnavailableReasonKey = null,
    Func<THost, string?>? DisplayName = null);

public static class ExpansionServiceCollectionExtensions
{
    public static IServiceCollection AddExpansions<THost>(this IServiceCollection services, IEnumerable<ExpansionDefinition<THost>> definitions)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(definitions);
        foreach (ExpansionDefinition<THost> definition in definitions)
        {
            services.AddSingleton(definition.Info);
        }

        return services;
    }
}
```

`src/WpfApp4.Abstractions/Services/Expansions/ExpansionSet.cs`:

```csharp
namespace WpfApp4.Services;

public sealed class ExpansionSet<THost>(THost host, IReadOnlyList<ExpansionDefinition<THost>> definitions,
    ILocalizationService localization, Action changed, Action? resetMachine = null)
{
    public IReadOnlyList<EmulatorExpansion> Expansions => [.. definitions.Select(Describe)];

    public IReadOnlyList<string> CopyExpansionIds =>
        [.. definitions.Where(d => d.Info.Scope == ExpansionScope.Copy).Select(d => d.Info.Id)];

    public bool Contains(string id) => Find(id) is not null;

    /// <summary>False for an unknown or unavailable id; raises <c>changed</c> only after a successful change.</summary>
    public bool SetAttached(string id, bool attached)
    {
        if (Find(id) is not { } definition || definition.UnavailableReasonKey?.Invoke(host) is not null) return false;
        if (!definition.SetAttached(host, attached)) return false;
        if (definition.Info.ResetsMachine) resetMachine?.Invoke(); // jedyne miejsce resetu: setter urządzenia już nie resetuje
        changed();
        return true;
    }

    private ExpansionDefinition<THost>? Find(string id) =>
        definitions.FirstOrDefault(d => string.Equals(d.Info.Id, id, StringComparison.OrdinalIgnoreCase));

    private EmulatorExpansion Describe(ExpansionDefinition<THost> d)
    {
        string? reasonKey = d.UnavailableReasonKey?.Invoke(host);
        string name = d.DisplayName?.Invoke(host) ?? (d.Info.NameKey is { } key ? localization.GetString(key) : d.Info.Name);
        return new(d.Info.Id, name, reasonKey is null, d.IsAttached(host), reasonKey is null ? null : localization.GetString(reasonKey));
    }
}
```

Rodzina drukarek, obok obecnego `PrinterExpansionViewModel.cs:6-33` (stare metody zostają do zadania 11):

```csharp
public interface IPrinterExpansionHost
{
    PrinterStatus? PrinterStatus { get; }

    /// <summary>Attach the profile, or detach it when it is the attached one (as the view models do today).</summary>
    bool SetPrinter(string profileId, bool attached);
}

public static IReadOnlyList<ExpansionDefinition<THost>> Definitions<THost>(string machineId, ExpansionBus bus,
    IReadOnlyList<PrinterPanelChoice> printers, Func<THost, string?>? unavailableReasonKey = null)
    where THost : IPrinterExpansionHost =>
    [.. printers.Select(p => new ExpansionDefinition<THost>(
        new ExpansionInfo(machineId, ExpansionPrefix + p.Id, p.Name, bus, McpNote: $"{p.Name}, {bus}"),
        host => string.Equals(host.PrinterStatus?.ProfileId, p.Id, StringComparison.OrdinalIgnoreCase),
        (host, attached) => host.SetPrinter(p.Id, attached),
        unavailableReasonKey))];
```

Moduł (pilot), `src/Modules/WpfApp4.Modules.Msx/MsxExpansions.cs`:

```csharp
internal static class MsxExpansions
{
    public static readonly IReadOnlyList<ExpansionDefinition<MsxViewModel>> All =
        PrinterExpansionViewModel.Definitions<MsxViewModel>("msx", ExpansionBus.Centronics, MsxViewModel.PrinterExpansionChoices);
}
// MsxModule.RegisterServices:  services.AddExpansions(MsxExpansions.All);
// MsxViewModel ctor:           _expansions = new(this, MsxExpansions.All, localizationService, () => OnPropertyChanged(nameof(Expansions)));
// public IReadOnlyList<EmulatorExpansion> Expansions => _expansions.Expansions;
// public IReadOnlyList<string> CopyExpansionIds => _expansions.CopyExpansionIds;
// public bool SetExpansionAttached(string id, bool attached) => _expansions.SetAttached(id, attached);
```

Tak wygląda urządzenie z regułą i zapisem po typie (ZX, zadanie 10):

```csharp
new ExpansionDefinition<ZxSpectrumViewModel>(
    new ExpansionInfo("zxspectrum", "melodik", "Melodik", ExpansionBus.ExpansionPort, ExpansionScope.MachineType, ResetsMachine: true,
        McpNote: "AY sound box for 16K/48K"),
    vm => vm.IsMelodikAttached,
    (vm, on) => { vm.IsMelodikAttached = on; return true; },
    vm => vm.CanAttachMelodik ? null : "Zx_MelodikBuiltInAy"),
```

## 4. MCP i zgodność wstecz

- **`set_expansion` i `expansions`**: bez zmian w kodzie (`McpServerHostedService.cs:998-1012`, `:778`). Działają na
  `IEmulatorExpansionController`, który VM implementuje dalej. Jedna różnica: `ExpansionSet` odmawia urządzeniu
  niedostępnemu. MCP i tak sprawdza `IsAvailable` przed wywołaniem (`:1006-1009`), więc zmienia się tylko wywołanie
  bezpośrednie z VM, a ZX już dziś tak się zachowuje.
- **Opis `expansionId`**: `HandleToolsList` (`:348`, dziś `static`) staje się metodą instancji i dokleja
  `ExpansionDescriptions.Describe(_serviceProvider.GetServices<ExpansionInfo>())`. To czysta funkcja w
  `src/WpfApp4/Services/Mcp/ExpansionDescriptions.cs`, jeden segment na maszynę:
  `msx: 'printer-fx80' (Epson FX-80, Centronics), 'printer-fx100' (...)`, z dopiskiem `resets the machine` przy
  `ResetsMachine`. Ręczny segment maszyny znika z `:524` w zadaniu, które ją przenosi. Uwagi przekrojowe (np. IEC
  „not with the exact 1541 mode”) trafiają do `McpNote` albo zostają w części ręcznej.
- **`McpServerTests`**: asercje fraz (`McpServerTests.cs:223-236`) dla przeniesionej maszyny zastępuje test
  `ExpansionCatalogTests`: każdy id z katalogu występuje w opisie. W `CreateServer` (`:116`) rejestrujemy jeden fałszywy
  `ExpansionInfo` i sprawdzamy, że trafia do opisu. Testy fałszywego emulatora (`:325-402`) się nie zmieniają.
- **Stan urządzeń**: pola `wiC64`, `rrNet`, `fujiNet`, `spectranet`, `printer` zostają, bo klienci i testy
  (`MachineInstancesTests.cs:254-281`) czytają je po nazwie.
- **settings.json**: identyfikatory się nie zmieniają, więc stare `MachineSetting.Expansions` (np.
  `"zxnet,spectranet"`, `"printer-fx80"`, `"drive-a-write,printer-fx80"`) odtwarzają się bez migracji. Kolejność się
  zgadza: profil, potem rozszerzenia (`MachineInstances.cs:161-174`), a nasłuch zapisu podpina się dopiero po
  odtworzeniu (`:183`), więc id niedostępny po odczycie nadal zostaje zapisany. Klucze `MachineProfiles` urządzeń
  `MachineType` się nie zmieniają. Zgodności pilnuje test z zadania 4.

## 5. Uczciwie o zakresie

**Co realnie znaczy „jedna klasa buduje rozszerzenie”:**

1. **Nowy model istniejącego urządzenia** (np. kolejna drukarka Centronics) to już dziś jeden wpis w `PrinterProfiles`:
   listy MCP liczą się same (`McpServerHostedService.cs:30-31`). Po migracji wpis trafi też automatycznie do
   katalogu, listy w VM i checklisty.
2. **Nowe urządzenie na istniejącej magistrali istniejącej maszyny** to: jeden wpis w `<Maszyna>Expansions.All`,
   kod urządzenia i podpięcie w sesji, ewentualnie dwa wpisy resx, testy urządzenia, akapit w docs. Lista, dyspozytor,
   trwałość, opis MCP i lista id w checkliście dzieją się same. To realny zysk: dziś 10-12 miejsc, potem 4-5.
3. **Urządzenie wymagające nowego okablowania rdzenia** (Spectranet: stronicowanie pamięci, flash, NMI; Interface 1 i
   Microdrive; hub FujiNet po UDP; ZX Printer jako urządzenie rastrowe, nie `PrinterHost`; RR-Net na porcie
   rozszerzeń C64 z arbitrażem kartridża) **nie** powstanie z jednej klasy. Deklaracja opisze tylko jego
   powierzchnię zarządczą, a emulacja zostaje ręczna, bo na tym polega praca.
4. **Nowa maszyna z jednej klasy: nieosiągalne.** Potrzebne są CPU, magistrala, wideo, sesja, VM, widok, profile i
   media. Da się usunąć tylko szum rejestracji: trzy wpisy w `WpfApp4.csproj` (zadanie 12; `appsettings.json` ma
   `EnableAutoDiscovery: true`, więc wpis `Entries` jest opcjonalny) oraz wpis checklisty, który już generuje
   `scripts/emulation-checklist.ps1 new`.

**Zostaje bespoke:** karty XAML i `AutomationId`, przyciski urządzeń (NMI Spectranet), status tekstowy w UI,
istniejące pola stanu MCP, wzajemne wykluczenia (wyrażone w regule dostępności, ale napisane ręcznie), reset po
podłączeniu, trwałość `MachineType`, dynamiczne listy zależne od stanu (napędy TRS-80, `Trs80ViewModel.cs:110-122`).

**Następny etap (poza tym planem): hydraulika drukarek.** Osiem plików `*.Printer.cs` jest prawie identycznych
(`MsxEmulatorSession.Printer.cs`, 37 linii) i do tego dochodzą przekazania w VM (`MsxViewModel.cs:141-149`,
`846-875`). Wspólny adapter nie może leżeć w `WpfApp4.Abstractions`, dopóki `PrinterHost` jest per-ALC. Kierunek:
mały `IPrinterPort` w `WpfApp4.Emu.Abstractions` (współdzielony), który implementuje `PrinterHost`, plus
`PrinterControllerAdapter` w `WpfApp4.Abstractions`. Osobny dokument, gdy katalog się sprawdzi.

## 6. Plan migracji

Każde zadanie to osobny commit z zielonym buildem. Weryfikacja wspólna:

```powershell
dotnet build WpfApp4.slnx --nologo -v minimal
dotnet test WpfApp4.slnx --no-build --nologo -v minimal --filter "FullyQualifiedName~<Filtr>"
```

Na końcu każdego zadania: pełne `dotnet test WpfApp4.slnx --no-build --nologo -v minimal`. Wycofanie: `git revert`
commita zadania. Zadania 1-5 nie zmieniają zachowania aplikacji.

**1. Kontrakty.** Pliki: `src/WpfApp4.Abstractions/Services/Expansions/{ExpansionInfo,ExpansionDefinition,ExpansionSet}.cs`
(kod z §3), test `tests/WpfApp4.Abstractions.Tests/ExpansionSetTests.cs`. Testy:
`Expansions_MapsInfoAndLocalizesNameKeyAndReason`, `CopyExpansionIds_OnlyCopyScope`,
`SetAttached_UnknownOrUnavailable_ReturnsFalseWithoutChanged`, `SetAttached_Success_RaisesChangedOnce`,
`SetAttached_IdIsCaseInsensitive`, `AddExpansions_RegistersEachInfo`, oraz (decyzja 2, reset realny)
`SetAttached_ResetsMachineFlag_InvokesResetOnceAfterChange` (kolejność: setter, reset, `changed`),
`SetAttached_WithoutFlag_DoesNotReset`, `SetAttached_FailedChange_DoesNotReset`. Filtr: `ExpansionSetTests`.
Wycofanie: usunąć nowe pliki.

**2. Rodzina drukarek.** Plik `src/WpfApp4.Abstractions/ViewModels/PrinterExpansionViewModel.cs`: dodać
`IPrinterExpansionHost` i `Definitions<THost>` (stare metody zostają). Test
`tests/WpfApp4.Abstractions.Tests/PrinterExpansionDefinitionsTests.cs`: `Definitions_IdsArePrinterPrefixedAndCopyScoped`,
`Definitions_IsAttachedFollowsProfile`, `Definitions_PassUnavailableKey`. Filtr: `PrinterExpansionDefinitionsTests`.

**3. Pilot: MSX** (tylko dwie drukarki Centronics, jeden VM, istniejące testy `MsxViewModelTests.cs:31-47`). Pliki:
nowy `src/Modules/WpfApp4.Modules.Msx/MsxExpansions.cs`; `MsxModule.cs:19-28` (`AddExpansions`);
`MsxViewModel.cs`: `IPrinterExpansionHost` (jawna implementacja wołająca obecne `SetPrinter`, `:846`),
`PrinterExpansionChoices` z `private` na `internal`, pole `_expansions`, trzy składowe z §3 zamiast `:63` i `:145-149`.
Test w `tests/Modules/WpfApp4.Modules.Msx.Tests/MsxViewModelTests.cs`:
`Expansions_MatchCatalog` (id z `vm.Expansions` == id z `MsxExpansions.All`; `CopyExpansionIds` ==
`["printer-fx80","printer-fx100"]`). Istniejący `PrinterExpansion_CapturesBytesAndSurvivesBiosReconfiguration` ma
przejść bez zmian. Filtr: `MsxViewModelTests`. W działającej aplikacji przez MCP: `set_expansion`
`machineId=msx expansionId=printer-fx80 attached=true`, potem restart i `app_get_state`: drukarka nadal podłączona.
Wycofanie: revert 3 plików.

**4. Strażnicy katalogu i zgodności.** Nowy `tests/WpfApp4.Tests/ExpansionCatalogTests.cs` (provider jak
`EmulationChecklistTests.BuildEmulatorProvider`, `:19-41`; wydzielić metodę do wspólnego `internal static`
`TestModuleProvider`). Testy: `Catalog_MatchesLiveExpansions` (dla każdego kontrolera z co najmniej jednym
`ExpansionInfo` zbiór id z `Expansions` jest równy zbiorowi z katalogu, a maszyny jeszcze bez wpisów są pomijane),
`Catalog_CopyIdsMatchScope`, `Catalog_IdsAreUniqueAndKebabCase`, `Catalog_NameKeysExistInBothResx`
(`src/WpfApp4/Resources/Strings.resx` i `Strings.pl.resx`). W `tests/WpfApp4.Tests/MachineInstancesTests.cs`:
`[Theory] LegacyExpansionStrings_StillRestore`, który zasiewa `MachineSetting("msx",1,null,"printer-fx80")` (i
kolejne maszyny w następnych zadaniach) i sprawdza `IsAttached` po `Open`. Filtr:
`ExpansionCatalogTests|MachineInstancesTests`.

**5. Opis MCP z katalogu.** Nowy `src/WpfApp4/Services/Mcp/ExpansionDescriptions.cs` (`Describe(IEnumerable<ExpansionInfo>)`,
sortowanie po `MachineId`, potem w kolejności rejestracji). `McpServerHostedService.cs`: `HandleToolsList` jako
metoda instancji, segment `msx: Centronics printers ...` usunięty z `:524` i zastąpiony wynikiem `Describe`.
Testy: `ExpansionDescriptionsTests.Describe_OneSegmentPerMachine_WithResetNote` (jednostkowy);
`ExpansionCatalogTests.McpDescription_ListsEveryCatalogId`; w `McpServerTests.cs:231` asercję
`"msx: Centronics printers"` zmienić na `"msx: 'printer-fx80'"`. Filtr: `ExpansionDescriptions|McpServerTests|ExpansionCatalog`.
Wycofanie: revert, bo opis wraca do tekstu ręcznego.

**6. Amstrad CPC i CP/M.** `AmstradViewModel.cs:63,145-149` jak w pilocie. `CpmViewModel.cs:72-82`: drukarki z
rodziny plus `drive-a-write` (`Disk`, `Copy`, bez resetu). Nowe `AmstradExpansions.cs`, `CpmExpansions.cs`, rejestracja
w modułach, usunięcie segmentów `amstrad:` i `cpm:` z `:524`. Istniejące testy `AmstradViewModelTests.cs:156-173`,
`CpmViewModelTests.cs:107-151` bez zmian. Dopisać przypadki do `LegacyExpansionStrings_StillRestore`
(`"drive-a-write,printer-fx80"`). Filtr: `Amstrad|Cpm|ExpansionCatalog`.

**7. Atari 800 i rodzina CBM.** Atari: `fujinet` (`Network`, `ResetsMachine: true`) i drukarka SIO. **Pułapka:**
Atari odłącza dowolną drukarkę, a nie tylko podłączoną (`Atari800ViewModel.cs:187-192`). Zachować to w
`IPrinterExpansionHost.SetPrinter` i nie zmieniać `Atari800ViewModelTests.cs:484-493`. CBM: `CbmViewModel.cs:123-132,272`.
Klasa bazowa przyjmuje tablicę od podklasy, `HardwareExpansions` (`:207`) i `Vic20ViewModel.cs:15-21,69-78` stają się
definicjami (`Memory`, `NameKey` jak dziś). Dotyczy VIC-20, Plus/4 i PET. Testy `PetPrinterTests`, `Plus4PrinterTests`
i testy VIC-20 bez zmian. Filtr: `Atari800|Pet|Plus4|Vic20|ExpansionCatalog`.

**8. C64.** `EmulatorViewModel.cs:142-180,257-277`: `wic64` (`UserPort`), `rrnet` (`ExpansionPort`), drukarki IEC z
kluczem `Emulator_PrinterNeedsHle` przy `Exact1541`. Settery zachowują obecne `OnPropertyChanged` i
`CartridgeSlot.RefreshState()`. Segment IEC z `:524` przechodzi do `McpNote` drukarek C64. Testy
`C64PrinterTests.cs:151-209`, `C64SerialInterfaceTests.cs:112,645`, `MachineInstancesTests.Mcp_C64NetworkDeviceStaysWithItsCopyAfterRestart`
bez zmian. Filtr: `C64|MachineInstances|ExpansionCatalog`.

**9. TRS-80 i Apple-1.** TRS-80 (`Trs80ViewModel.cs:92-136`): `expansion-interface`, `ram<kb>` z
`Trs80Machine.RamSizesKb`, `drive-N` i `drive-N-write` z `DisplayName` (nazwa dyskietki), drukarki z kluczem
`Trs80_NeedsInterface`. Test `Trs80ViewModelTests.cs:288` sprawdza klucz powodu, więc ma przejść. Apple-1 (`Apple1ViewModel.cs:70-76`):
`ram8..ram48`. Filtr: `Trs80|Apple1|ExpansionCatalog`.

**10. ZX Spectrum** (największe ryzyko, dlatego na końcu). `ZxSpectrumViewModel.cs:556-646`: `kempston` i `melodik`,
`interface1` (`MachineType`, dotychczasowe klucze `MachineProfiles` zostają w VM), `zxnet`, `spectranet` i `zxprinter`
(`Copy`). Angielskie powody z `:559-573` i `:679-693` przenieść do resx (`Zx_*Unavailable`, pl i en). Kempston na
TC2048 to „wbudowany”: `IsAttached` zwraca true przy `HasBuiltInKempston` (`:559`). Zachować kolejność id
(`CopyExpansionIds` = `zxnet, spectranet, zxprinter`). Testy `ZxSpectrumViewModelTests.cs:422-488`, `ZxTimexTests`,
`MachineInstancesTests.TheZxNetLead_StaysWithItsCopy_AcrossARestart` bez zmian, z wyjątkiem `:488`
(`Contains("ROM", reason)`): klucz resx musi dalej dawać tekst z „ROM” w `StubLocalizationService` albo test sprawdza
klucz. Filtr: `ZxSpectrum|MachineInstances|ExpansionCatalog`. Weryfikacja MCP: `set_expansion` `kempston`, `interface1`,
`zxnet` w dwóch kopiach (`docs/emulation/zx-net.md`).

**11. Dokumentacja i sprzątanie.** `machine-capabilities-checklist.json`: pole `expansions` (lista id) w każdej
maszynie; `EmulationChecklistTests`: nowy `Checklist_ExpansionIds_MatchCatalog`; wpis w `machines-roadmap.md`;
`AGENTS.md`: jedna linia „nowe rozszerzenie = wpis w `<Maszyna>Expansions`”. Usunąć z `:524` resztę ręcznego tekstu
przeniesionych maszyn oraz nieużywane `PrinterExpansionViewModel.CreateExpansions/CopyExpansionIds/SetAttached`.
Na koniec `pwsh -File scripts/emulation-checklist.ps1 validate`. Filtr: `EmulationChecklist|ExpansionCatalog|McpServerTests`.

**12. (opcjonalne, maszyny) Moduły z globa.** `WpfApp4.csproj`: `ProjectReference` i `_AppModuleProject` z
`..\Modules\*\*.csproj`, a 15 grup `_XxxDeps` (`:166-180`) i ich `Copy` zastąpione jedną grupą z metadanymi
`ModuleDir` (batching jak w `:150-160`). Akceptacja: lista plików w `bin\Debug\net10.0-windows\Modules\*` przed
zmianą i po niej jest identyczna (porównanie `Get-ChildItem -Recurse | Select Name`), a `EmulationChecklistTests`
są zielone. Wycofanie: revert jednego pliku.

**Warstwa kart PC (osobny projekt: [card-resource-layer-design.md](2026-12-02-card-resource-layer-design.md)).** Zmienia
kolejność tylko tak: jej zadania K1-K4 (kontrakty, katalog PC, plik, zapis kopii; bez CPU x86 i ROM-ów) nie zależą od
zadań 5-12 i mogą iść równolegle. K5 (most do `ExpansionSet`: `ExpansionScope.Configuration`, `ExpansionBus.Isa/Mca`,
addytywnie) wymaga zadania 5, a K6 (`machine_configure`) wymaga K5. Zadania 6-10 i 12 bez zmian. Zadanie 11 dopisuje
id kart PC dopiero z modułem T11. Decyzję 3 rozstrzyga tamten dokument: szkielet zostaje i jest używany.

## 7. Ryzyka i decyzje dla użytkownika

## 7. Decyzje (rozstrzygnięte przez użytkownika, nie pytać ponownie)

1. **Język `name`/`unavailableReason` w MCP podąża za językiem UI** (pl-PL po polsku, resx). Klienci MCP opierają się
   na `id`. Nazwy własne zostają literałami.
2. **`ResetsMachine` wykonuje realny reset.** `ExpansionSet` po udanym `SetAttached` wywołuje `resetMachine`, gdy
   `Info.ResetsMachine`. **Konsekwencja przy migracji (zadania 7, 9, 10):** przenosząc urządzenie z resetem (ZX
   Spectranet/Melodik/Kempston, Atari fujinet, TRS-80 interfejs rozszerzeń, C64 serial) usunąć reset z jego settera
   i oddać go fladze, inaczej będzie podwójny reset. Test na maszynę: jeden reset na przełączenie (licznik resetów).
   `resetMachine` w VM to obecna ścieżka restartu (`ExecuteWithEmulationRestart` lub `Reset()`).
3. **WSTRZYMANE (2026-12-02): nie usuwać `Emu.Abstractions/Configuration` ani `IMachineFamily`.** Rekonesans pokazał,
   że to model kart ISA z poprzedniej iteracji (`..\wpf-app`: sloty, `ResourceClaim`, arbiter, walidator konfiguracji),
   skopiowany przy imporcie (commit `6363d5a`) jako lądowisko pod T11-T17 (PC/XT/AT/PS/2/386, projektant konfiguracji).
   Kontrakty `Machines/MachineConfigurationContracts.cs` są niemal identyczne z wersją z `wpf-app`. Warstwa kart x86
   zostanie zaprojektowana osobno i zintegrowana z `ExpansionSet`, wtedy decyzja zapadnie na nowo.
4. **Opisy narzędzi MCP generuje metoda MCP z katalogu** (`ExpansionDescriptions.Describe`, zadanie 5); ręczny tekst
   per maszyna znika. Testy sprawdzają id, nie prozę.
5. **Trwałość `MachineType` zostaje w VM** (Kempston, Melodik, Interface 1). Pole `LegacySettingKey` w `ExpansionInfo`
   dopiero przy trzecim urządzeniu tego typu poza ZX.
