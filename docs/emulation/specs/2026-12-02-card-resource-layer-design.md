# Warstwa kart i zasobów (PC/ISA/MCA) — projekt

Status: **projekt, nic nie zaimplementowano**. Dotyczy importu T10-T17 (`docs/import/tasks/t1*.md`) i integracji z
`ExpansionSet` ([deklaratywne rozszerzenia](2026-12-02-declarative-extensions-design.md)). Numery linii sprawdzone na `a968680` i drzewie roboczym z pilotem
MSX. Ścieżki `wpf-app` są względne wobec `..\wpf-app` (repozytorium referencyjne, tylko do odczytu).

## 1. Decyzja: model kart = istniejące kontrakty `Configuration/Machines`, `ExpansionSet` = cienki widok obecności

**Rekomendacja: wariant (a), z czterema zmianami w kontraktach.** `MachineConfigurationContracts.cs` w
`WpfApp4.Emu.Abstractions` staje się jedynym modelem maszyny z gniazdami. Walidator, format pliku i pomocnik zworek
(kod z `wpf-app`) trafiają obok niego, do tego samego współdzielonego zestawu. Katalog kart PC to dane w nowym projekcie
bez WPF. `ExpansionSet` zostaje bez zmian w kodzie. Dla PC dostaje definicje wygenerowane z katalogu („rodzina” jak
drukarki), więc `expansions`/`set_expansion` działają też na PC, ale tylko jako przełącznik obecności.

Uzasadnienie względem ograniczeń:

| Kryterium | Dlaczego (a) |
|---|---|
| Koszt importu T11-T17 | Kontrakty w wpfApp4 są kopią z `wpf-app` (`MachineConfigurationContracts.cs:1-243`). Walidator (`wpf-app/.../Families/Pc/Configurations/ConfigurationValidator.cs`, 197 linii), katalog (`ComponentCatalog.cs`, 269), migracja, plik, sklep, `BoardSwitches`, testy (`ConfigurationValidatorTests.cs` 341 linii, `JumperValidationTests.cs`, `ConfigurationFileTests.cs`) i UI projektanta T17 są napisane pod te typy. Wariant (b) oznaczałby przepisanie każdego z tych plików. |
| 8-bitowe rozszerzenia | Zero zmian: `ExpansionSet`, `ExpansionDefinition` i pilot MSX zostają. Dochodzą tylko addytywne wartości enumów (§6). |
| Typy między ALC | Współdzielone są tylko `WpfApp4.Abstractions` i `WpfApp4.Emu.Abstractions`, przy czym drugi po dokładnej nazwie (`ModuleAssemblyLoadContext.cs:9-25`, `:63`). Kontrakty, walidator i format pliku leżą w `Emu.Abstractions`, więc host (MCP, `MachineInstances`) czyta `ConfigurationCatalog` z DI i waliduje bez typów modułu. Dane kart (`PcCards`) żyją per ALC, ale są instancjami typów współdzielonych, a więc bezpieczne. Osobny projekt „model konfiguracji” nie byłby współdzielony, chyba że dopiszemy go do listy w ALC. Nie warto. |
| Testy headless (T17.04) | `WpfApp4.Emu.Abstractions` to `net10.0` bez WPF (csproj: `TargetFramework net10.0`). Katalog PC to nowy projekt `net10.0`. Walidator, katalog, plik i presety testuje xUnit bez CPU x86 i bez ROM-ów. |
| MCP | Katalog w DI daje wszystko: listę kart, zworek i złączy, opisy narzędzi (decyzja 4) i statusy z walidatora. Nowe narzędzie `machine_configure` (§4) obsługuje to, czego `set_expansion` (bool) nie wyrazi. |
| Zgodność `settings.json` | `MachineSetting` dostaje jedno opcjonalne pole tekstowe (§5). Stare pliki ładują się bez migracji, a równość rekordu (`UserSettings.cs:101`, `Machines.SequenceEqual`) działa, bo pole jest `string`. |

Odrzucone:

- **(b) uproszczenie lub zastąpienie.** Kafelki `wpf-app` sam porzucił na rzecz kart
  (`wpf-app/docs/emulation/machine-configurations.md:131-133`, `:267-268`). Model kart nie da się uprościć bez utraty
  wymagań: wielu kart, gniazd, złączy i zasobów.
- **(c) konfiguracja w `ExpansionDefinition`.** `SetAttached` przyjmuje bool. Port, IRQ i gniazdo wymagałyby drugiego
  modelu stanu i drugiego formatu zapisu.

### Co zostaje, co się zmienia, czego warstwa nie używa

| Typ (plik:linia w wpfApp4) | Los |
|---|---|
| `SlotBus`, `ComponentCategory`, `SlotSpec`, `IoRange`, `MemoryRange`, `ResourceSpec`, `JumperOption`, `JumperSpec`, `AttachmentKinds`, `AttachmentPointSpec`, `PlacedAttachment`, `PlacedComponent`, `MachineConfiguration`, `ConfigurationValidation`, `BoardSpec`, `BoardTiming` i pochodne, `ParameterSpec`/`ParameterOption`/`ParameterFiles`/`ParameterKind` (`MachineConfigurationContracts.cs:10-182`, `189-192`) | **zostają** bez zmiany kształtu. `MachineConfiguration` to format pliku `schema: 2` z `wpf-app` |
| `ResourceKind`, `ResourceClaim`, `ResourceConflict`, `IResourceArbiter`, `ResourceArbiter` (`DeviceConfiguration.cs:43-67`, `ResourceArbiter.cs:4-26`) | **zostają**, bo walidator ich używa |
| `IBoardCatalog`, `IComponentCatalog`, `IAttachmentCatalog`, `IConfigurationValidator`, `IConfigurationStore`, `IBoardSwitches`, `ConfigurationDialogContracts`, `ParameterGroup`, `CoprocessorNaming` | **zostają**. Nowy `ConfigurationCatalog` implementuje trzy interfejsy katalogów jawnie, więc przenoszony kod T11/T17 (`BoardSwitches(IBoardCatalog)`, VM projektanta) kompiluje się bez zmian |
| `ComponentDescriptor` (`:98-106`) | **zmiana**: + `int MaxInstances = 1`; `Boards` zawsze jawne (znika tabela wykluczeń `wpf-app ComponentCatalog.cs:151-176`); `Caption`/`Description` niosą **klucze resx** |
| `AttachmentDescriptor` (`:152`) | **zmiana**: + `IReadOnlyList<string>? SettingKeys`. Zastępuje `switch` po id w `wpf-app PlacedSettings.cs:112-124` |
| `ConfigurationIssue` (`:187`) | **zmiana**: `string Message` → `IReadOnlyList<string> Args`. Tekst składa host z resx `ConfigIssue_<code>` (decyzja 1: język UI) |
| `IDeviceConfig`, `ConfigFieldKind`, `ConfigChoice`, `ConfigField`, `IDeviceConfigSchema<T>`, `IConfigurableTile`, `IHardwareTile`, `IHardwareTileState`, `IDeviceConfigStore<T>` (`DeviceConfiguration.cs:6-40`, `69-147`), `ConfigurableTile`, `HardwareTile` (`RequiresReset => true`, `HardwareTile.cs:42`), `SwitchHardwareTile`, `DeviceConfigStore`, `PcTileIds` | **nieużywane przez warstwę** (model kafelków). Ustawienia kart wyraża wyłącznie `JumperSpec`, a schematy AdLib/HDC/FDC/Covox (`wpf-app PlacedSettings.cs:96-104`) zamieniamy na zworki w katalogu. Zgodnie z decyzją użytkownika **nie usuwamy ich w tym planie**; patrz D1 |
| `ActiveConfigurationSelection` (`Emu.Machines.C64/Contracts/ActiveConfigurationSelection.cs:10`) | nieużywany: zastępuje go konfiguracja per kopia w VM. Wisi na typach istniejących tylko w `wpf-app` (`:8`). D1 |
| `BoardSection`/`BoardSlot` w `Emu.Runtime/Profiles/MachineProfile.cs:11-21` | nieużywane: płyty deklarujemy w kodzie (§2), a nie w `machine.json` |

Reguła tekstów w rekordach: **klucz resx** (prefiks `Pc_`) w polach `ComponentDescriptor.Caption/Description`,
`JumperSpec.Label`, `AttachmentDescriptor.Caption/Description`, `ParameterSpec.Label/Help` i
`ParameterOption.Label`. **Literał** w polach `Id`, `Code`, `OriginalName`, `BoardSpec.DisplayName` (nazwy własne,
np. „Sound Blaster 2.0”), `JumperOption.Label` i `AttachmentPointSpec.Label` (oznaczenia techniczne: „IRQ 7”, „220h”,
„COM1 (3F8h, IRQ4)”, „A:”). Zgodność pilnuje test K2.

## 2. Opis maszyny PC: płyta, gniazda, karty, złącza, zasoby

```
ConfigurationCatalog (1 na moduł, singleton w DI)       MachineConfiguration (1 na kopię maszyny, zapis)
 ├ Boards: BoardSpec  ── Slots: SlotSpec(id, bus)        ├ BoardKey
 │                     └ Parameters (cpu, bios), Planar  ├ Parameters { cpu: 8086 }
 ├ Components: ComponentDescriptor                        └ Components: PlacedComponent
 │   ├ RequiredBus, Boards, ExclusiveGroup, Requires          ├ ComponentId, SlotId  (instancja = SlotId ?? ComponentId)
 │   ├ Resources (stałe), Jumpers (opcja → zasoby)            ├ Settings { port: "0x220", irq: "5" }  (klucze = Jumpers)
 │   └ AttachmentPoints (driveA, hd0, com, lan…)              └ Attachments { driveA: floppy-35-144 {image} }
 └ Attachments: AttachmentDescriptor (Kind, Cards, SettingKeys)
```

- **Instancja karty** to gniazdo (`SlotId`). Element bez gniazda (koprocesor, magnetofon, planar) występuje najwyżej
  raz (`duplicate-component`, `wpf-app ConfigurationValidator.cs:61-62`). Wiele kart tego samego typu nie wymaga
  nowego pola. Walidator liczy zasoby per egzemplarz (`:81`, właściciel `id#index`), a MCP adresuje kartę gniazdem.
  `MaxInstances` (domyślnie 1) mówi, ile egzemplarzy umie zbudować maszyna. Mapper z `wpf-app` ma jeden COM1 i jeden
  LPT1 (`PcHardwareMapper.cs:65-67`), więc dwie karty `serial` dają `instance-limit`, dopóki T12 nie podniesie limitu.
- **Płyty** deklarujemy w kodzie (`PcBoards`). Dane kopiujemy z sekcji `board` w
  `wpf-app/machines/pc/*/machine.json`: gniazda, RAM, zegary, `onboard`, `timing` i parametry `cpu`/`bios`. wpfApp4
  nie ma katalogu `machines/`. Jedna deklaracja w kodzie jest testowalna bez plików i bez `ProfileLoader`.

### Karta jako jedna deklaracja

```csharp
// src/Emulation/WpfApp4.Emu.Machines.Pc.Configuration/PcCards.cs  (namespace WpfApp4.Emu.Machines.Pc.Configuration; per ALC)
internal static class PcCards
{
    public static readonly ComponentDescriptor SoundBlaster = new(
        CardIds.SoundBlaster, ComponentCategory.Sound, Code: "SB",
        Caption: "Pc_Card_Sb", Description: "Pc_Card_Sb_Desc",               // klucze resx
        RequiredBus: SlotBus.Isa8, ExclusiveGroup: null, Boards: PcBoards.IsaBoards, Requires: [],
        OriginalName: "Sound Blaster 2.0",
        // Zworki jak na karcie (domyślnie 220h/IRQ7/DMA1; wpf-app ComponentCatalog.cs:236-241, źródło: podręcznik Creative)
        Jumpers:
        [
            new("port", "Pc_Jumper_Port", [IoOnly(0x220, "220h", 0x22F), IoOnly(0x240, "240h", 0x24F)], "0x220"),
            new("irq", "Pc_Jumper_Irq", [Irq(2), Irq(3), Irq(5), Irq(7)], "7"),
            new("dma", "Pc_Jumper_Dma", [Dma(0), Dma(1), Dma(3)], "1"),
        ]);

    public static readonly ComponentDescriptor Serial = new(
        CardIds.Serial, ComponentCategory.Serial, "COM", "Pc_Card_Serial", "Pc_Card_Serial_Desc",
        SlotBus.Isa8, null, PcBoards.IsaBoards, [], OriginalName: "IBM Asynchronous Communications Adapter",
        AttachmentPoints: [new("port", AttachmentKinds.Serial, "COM")],
        Jumpers: [new("port", "Pc_Jumper_Address", [Port(0x3F8, "COM1 (3F8h, IRQ4)", 0x3FF, 4), Port(0x2F8, "COM2 (2F8h, IRQ3)", 0x2FF, 3)], "0x3F8")],
        MaxInstances: 1);                                                       // 2, gdy mapper T12 zbuduje drugi UART
}
```

Co **wynika** z deklaracji (nic z tego nie piszemy ręcznie per karta):

| Odbiorca | Co dostaje |
|---|---|
| Walidator | gniazdo, magistrala, płyta, grupa, wymagania, zasoby stałe i ze zworek, złącza, limit egzemplarzy |
| MCP `machine_configure get` | karty z gniazdami, wybrane zworki, wyliczone zasoby (`io`, `irq`, `dma`, `memory`), złącza z urządzeniami, `issues` (konflikty) i katalog opcji |
| MCP `expansions`/`set_expansion` | `ExpansionInfo` i definicja obecności (§6), opis narzędzia generowany z katalogu (decyzja 4) |
| Zapis | klucze `Settings` = klucze zworek, walidowane (`jumper-value`); id kart i urządzeń |
| UI (T17.06) | paleta (`CompatibleWith(board)`), ComboBoxy zworek (`JumperSpec.Options`), urządzenia złącza (`CompatibleWith(card, point)`) |
| Testy strażnicze | klucze resx istnieją, domyślna opcja zworki należy do opcji, presety przechodzą walidację, każda karta ma fabrykę |

Co **zostaje ręczne** (bez złudzeń):

- **Emulacja urządzeń** (UART 8250, OPL2, DSP SB, DP8390, 8272, WD1003, CGA/EGA/VGA): T11-T16.
- **Okablowanie magistrali** (dekoder portów, IRQ do PIC, DMA do 8237): jedna fabryka na id karty w module maszyny.
  Czyta zworki przez `PlacedSettings.Value(card, "irq", placed.Settings)`, więc adres i IRQ pochodzą z deklaracji.
  Test T11 `Catalog_EveryCardHasFactory` pilnuje, żeby żadna karta nie została bez fabryki.
- **Mapper** (`wpf-app PcHardwareMapper.cs`, 310 linii): w T11 przepisany z flag (`Com1: bool`, `:65-84`) na pętlę.
- **Nośniki**: `hd0`/`driveA` montowane przy starcie przez `IMediaHolder`, `MediaLocks` i `MediaFileVersion`
  (AGENTS.md). Konfiguracja nie trzyma blokad, a zmiana dyskietki lub CD w biegu idzie przez `emulator_media`.
- **Przełączniki płyty** (`BoardSwitches`), option ROM-y, BIOS (licencja GLaBIOS: T11.03), MCA (brak kart: T15).

## 3. Walidacja i reguły (kod z `wpf-app`, poprawki)

Kody: `unknown-board`, `unknown-component`, `unknown-slot`, `no-slot`, `slot-occupied`, `bus-mismatch`,
`board-mismatch`, `exclusive-group`, `requires`, `duplicate-component`, `instance-limit` (nowy), `jumper-value`,
`bad-setting`, `io-overlap`, `irq-conflict`, `dma-conflict`, `memory-overlap`, `attachment-point`,
`attachment-unknown`, `attachment-kind`, `attachment-card`, `parameter-unknown`, `parameter-value`,
`planar-required`. Wszystkie konflikty zasobów to błędy, bo ISA nie dzieli linii (`ConfigurationValidator.cs:102-113`).
`Fits`: ISA8 pasuje do ISA16, MCA tylko do MCA (`:182-183`).

Poprawki przy kopiowaniu:

1. `IsAtClassBoard` i ostrzeżenie `ram-low` (`:42-43`, `:192-193`) znikają, bo to wiedza o płytach. Gdy będzie
   potrzebne, wróci jako pole płyty.
2. `ComponentCatalog.IsExcludedFromBoard` (`:63-65`) znika. `Boards` każdej karty jest jawną listą, a test K2
   sprawdza, że `CompatibleWith` daje dla każdej płyty te same id co tabela z `wpf-app` (`ComponentCatalog.cs:143-176`).
3. `PlacedSettings.Evaluate` używa tylko zworek. AdLib ma stałe 388h-389h w `Resources`, FDC stałe IRQ6/DMA2,
   HDC zworkę `rom` z opcjami `Memory`, a Covox nie ma zasobów. Ustawienia urządzeń złącza sprawdza
   `AttachmentDescriptor.SettingKeys`. Adres MAC NE2000 waliduje urządzenie przy budowie maszyny (ręcznie, T16).
4. Komunikaty: `Args` zamiast polskiego tekstu. Host formatuje `ConfigIssue_<code>` (resx pl/en) z nazwami kart
   (`Caption` → resx, inaczej `OriginalName`).

## 4. MCP dla PC

**`expansions`/`set_expansion` (bez zmian w kodzie MCP, `McpServerHostedService.cs:737`, `:778`, `:998-1012`).** Lista
zawiera **każdą** kartę katalogu modułu. Karta niepasująca do bieżącej płyty ma `isAvailable: false` z powodem, więc
`ExpansionCatalogTests.Catalog_MatchesLiveExpansions` (`tests/WpfApp4.Tests/ExpansionCatalogTests.cs:47-67`) działa bez
zmian. Semantyka obecności:

- `attached: true` wkłada kartę z domyślnymi zworkami do pierwszego wolnego pasującego gniazda (kolejność gniazd
  płyty). Gdy karta już jest, nic nie robi. Gdy wynik miałby błąd walidatora, karta jest wcześniej niedostępna z
  krótkim powodem (`Pc_Unavailable_NoFreeSlot`, `_Board`, `_Conflict`, `_Exclusive`, `_Requires`, `_BuiltIn`). Wtedy
  MCP zwraca istniejący błąd `"{name} is not available: {reason}"` (`:1006-1009`).
- `attached: false` usuwa jedyny egzemplarz. Przy dwóch egzemplarzach zwraca `false`, a opis narzędzia odsyła do
  `machine_configure`. Element planarny jest niedostępny z powodem `_BuiltIn`.
- Każda karta ma `ResetsMachine: true`, więc `ExpansionSet` po zmianie robi realny reset (decyzja 2). Tak wygląda
  „zastosuj teraz”.

**Nowe narzędzie `machine_configure`** (osobne, bo `emulator_control` ma już ponad 30 akcji). Argumenty: `machineId`,
`action`, `configuration` (obiekt w kształcie pliku), `presetId`, `filePath`, `includeCatalog`.

| `action` | Działanie |
|---|---|
| `get` | `configuration` (zapisana), `board`, `presetId`, `resetPending`, `valid`, `cards[]` (`slot`, `componentId`, `name`, `bus`, `jumpers`, `resources` jako zakresy hex, `attachments`), `freeSlots[]`, `issues[]` (`severity`, `code`, `message` w języku UI, `slot`, `componentId`). Z `includeCatalog` dochodzi `catalog` (karty zgodne z płytą: zworki z opcjami, złącza z urządzeniami) |
| `set` | zastępuje całą konfigurację: parsowanie jak plik, zapis. Konfiguracja z błędami **też się zapisuje**, żeby dało się ją poprawiać krokami, a odpowiedź to `get` |
| `apply` | realny reset kopii, która buduje się z zapisanej konfiguracji |
| `revert` | zapisana := aktywna (to, z czego zbudowano działającą maszynę) |
| `load` | `presetId` (wbudowany) albo `filePath` (import pliku `schema: 2`, także z `wpf-app`). Tylko zapis, bez resetu |
| `save` | eksport do `filePath` (zapis atomowy) |

Zastosowanie po restarcie maszyny: maszyna zawsze buduje się z **zapisanej** konfiguracji przy `power_on` i przy
każdym `reset` (MCP, UI, `apply`, reset z `ExpansionSet`). `resetPending = !Equals(Configuration, ActiveConfiguration)`
(porównanie JSON). Start lub reset przy błędach walidatora jest odrzucany, a działająca maszyna zostaje nietknięta:
`InvalidOperationException("Configuration of 'pcxt' has errors: irq-conflict (slot4: sb), io-overlap (...). Fix them
with machine_configure or revert.")`, pierwsze trzy. `select_profile` na PC oznacza wczytanie presetu i reset. Profile
PC to presety (`AvailableProfileIds`).

Błędy są po angielsku, jak reszta MCP; `message` w `issues` podąża za językiem UI. Maszyna bez warstwy dostaje
`Emulator 'c64' does not implement IEmulatorConfigurationController.` (`Require<T>`, `:901-904`), a opis narzędzia
dodaje „8-bit machines: use set_expansion”. Zły JSON zwraca `ArgumentException` z tekstem `ConfigurationFileException`.
Obcy `boardKey` i nieznany `presetId` zwracają listę dozwolonych wartości, jak przy `expansionId`.

Opis narzędzia: stały tekst akcji plus segment generowany z `IEnumerable<ConfigurationCatalog>` (`machineId: boards
…; cards …`), tą samą funkcją co `ExpansionDescriptions` (decyzja 4). Status `emulator_control` dostaje addytywne
pole `configuration: { presetId, board, valid, resetPending, errors, warnings }` dla kontrolerów z warstwą.

## 5. Zapis, wersje, migracja

- **Kopia maszyny**: `MachineSetting(ModuleId, Number, ProfileId, Expansions, Configuration)` (`UserSettings.cs:8`,
  nowe 5. pole `string? Configuration = null`). Wartość to zwarty JSON `MachineConfiguration` ze `schema: 2`, w
  `%LOCALAPPDATA%\WpfApp4\settings.json` (`JsonUserSettingsService.cs:335-336`). `ProfileId` = preset, z którego kopia
  wyszła, `Expansions` zostaje `null` (scope `Configuration`, §6). Kolejność odtwarzania w `MachineInstances.Open`:
  profil, potem konfiguracja, potem rozszerzenia (`MachineInstances.cs:161-174`). Uszkodzony JSON trafia do logu, kopia
  startuje z presetem, a tekst zostaje w ustawieniach do pierwszej zmiany (jak niedostępne id, `:167`).
- **Format i wersja**: plik = `MachineConfiguration` w camelCase (jak `wpf-app ConfigurationFile.cs:16-20`). `schema`
  jest obowiązkowe przy zapisie (`2`). Odczyt: `2` przechodzi, `>2` daje błąd „plik z nowszej wersji”, brak lub `1`
  daje błąd „schemat 1 nieobsługiwany; otwórz i zapisz w wpf-app” (D3). Gdy wpfApp4 zmieni format, podnosi `schema`
  na 3 i dopisuje krok `ToLatest`, ale dopiero wtedy.
- **Presety z `wpf-app`**: 18 plików `wpf-app/machines/configurations/pc/*.json` (wszystkie `schema: 2`, sprawdzone)
  kopiujemy bez zmian jako `EmbeddedResource` do `Pc.Configuration/Presets/`. Nazwa w UI pochodzi z resx
  `PcPreset_<id>`, a `name` zostaje dla zgodności. Obrazy (np. `pcdos-games-hdd-32mb.img`) to nazwy plików lokalnych.
- **Profile użytkownika `wpf-app`** (`%LOCALAPPDATA%\WpfApp\configurations`, `wpf-app ConfigurationStore.cs:8`):
  import pojedynczo przez `machine_configure load filePath=…`, bez importu hurtowego. Biblioteka profili
  (`%LOCALAPPDATA%\WpfApp4\configurations`) należy do T17.12. Wtedy poprawić `EmulationOptions.ConfigurationsDirectory`,
  które dziś wskazuje `WpfApp` (`Emu.Machines.C64/Options/EmulationOptions.cs:11`).
- **Dane niezaufane (T17.11)**: `Parse` odrzuca pliki > 1 MiB, `MaxDepth = 16` i id spoza `[a-z0-9-]`. Ścieżki obrazów
  rozwiązuje maszyna przy montażu (MediaLocks).

## 6. Typy (szkice)

`src/Emulation/WpfApp4.Emu.Abstractions/Configuration/Machines/ConfigurationCatalog.cs` (współdzielony):

```csharp
namespace WpfApp4.Emu.Abstractions.Configuration.Machines;

/// <summary>Everything the validator, MCP, UI and persistence know about one machine family. One DI singleton per module.</summary>
public sealed record ConfigurationCatalog(string MachineId, IReadOnlyList<BoardSpec> Boards,
    IReadOnlyList<ComponentDescriptor> Components, IReadOnlyList<AttachmentDescriptor> Attachments,
    IReadOnlyList<MachineConfiguration> Presets) : IBoardCatalog, IComponentCatalog, IAttachmentCatalog
{
    public BoardSpec? Board(string key) => Boards.FirstOrDefault(b => Same(b.Key, key));
    public ComponentDescriptor? Component(string id) => Components.FirstOrDefault(c => Same(c.Id, id));
    public AttachmentDescriptor? Attachment(string id) => Attachments.FirstOrDefault(a => Same(a.Id, id));

    public IReadOnlyList<ComponentDescriptor> CompatibleWith(string boardKey) =>
        [.. Components.Where(c => c.Boards.Contains(boardKey, StringComparer.OrdinalIgnoreCase))];

    public IReadOnlyList<AttachmentDescriptor> CompatibleWith(string cardId, string pointId) =>
        Component(cardId)?.Points.FirstOrDefault(p => p.Id == pointId) is not { } point ? [] :
        [.. Attachments.Where(a => a.Kind == point.Kind
            && (point.Devices is null || point.Devices.Contains(a.Id, StringComparer.OrdinalIgnoreCase))
            && (a.Cards.Count == 0 || a.Cards.Contains(cardId, StringComparer.OrdinalIgnoreCase)))];

    IReadOnlyList<BoardSpec> IBoardCatalog.All => Boards;
    BoardSpec? IBoardCatalog.Find(string key) => Board(key);
    IReadOnlyList<ComponentDescriptor> IComponentCatalog.All => Components;
    ComponentDescriptor? IComponentCatalog.Find(string id) => Component(id);
    IReadOnlyList<AttachmentDescriptor> IAttachmentCatalog.All => Attachments;
    AttachmentDescriptor? IAttachmentCatalog.Find(string id) => Attachment(id);

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
```

Zmiany w `MachineConfigurationContracts.cs` (tylko różnice):

```csharp
public sealed record ComponentDescriptor(/* ...bez zmian... */ string? OriginalName = null, int MaxInstances = 1);
public sealed record AttachmentDescriptor(string Id, string Kind, string Code, string Caption, string Description,
    IReadOnlyList<string> Cards, IReadOnlyList<string>? SettingKeys = null);           // null = brak ustawień
public sealed record ConfigurationIssue(ConfigurationIssueSeverity Severity, string Code, IReadOnlyList<string> Args,
    string? ComponentId = null, string? SlotId = null, string? ParameterKey = null);   // Args: id i wartości, invariant
```

`ConfigurationValidator.cs`, `PlacedSettings.cs` i `ConfigurationFile.cs` w tym samym katalogu (kopia z `wpf-app`):

```csharp
public sealed class ConfigurationValidator(ConfigurationCatalog catalog) : IConfigurationValidator
{
    public ConfigurationValidation Validate(MachineConfiguration configuration);  // ciało: wpf-app :16-116 z poprawkami z §3
    internal static bool Fits(SlotBus card, SlotBus slot) => card == slot || (card == SlotBus.Isa8 && slot == SlotBus.Isa16);
}

public static class PlacedSettings   // tylko część zworkowa wpf-app :47-93, :136-160
{
    public static JumperOption Chosen(JumperSpec jumper, IReadOnlyDictionary<string, string>? settings);
    public static int Value(ComponentDescriptor card, string key, IReadOnlyDictionary<string, string>? settings);
    public static IEnumerable<ResourceClaim> Claims(ComponentDescriptor card, PlacedComponent placed); // stałe + zworki
    public static bool TryParse(string text, out int value);                                         // "0x220" | "7"
}

public sealed class ConfigurationFileException(string message, Exception? inner = null) : Exception(message, inner);

public static class ConfigurationFile
{
    public const int Schema = 2;
    public static MachineConfiguration Parse(string json);          // wymagane pola, limity, schema == 2
    public static string Serialize(MachineConfiguration c, bool indented = false);
    public static void Write(string path, MachineConfiguration c);  // .tmp + File.Move, jak wpf-app :66-86
}
```

`src/WpfApp4.Abstractions/Services/EmulatorExtensionContracts.cs` (kontrakt MCP, wymóg AGENTS.md):

```csharp
/// <summary>Machines built from a board, cards in slots and devices on card connectors (PC family).</summary>
public interface IEmulatorConfigurationController
{
    ConfigurationCatalog Catalog { get; }

    /// <summary>The saved configuration; the machine is built from it at the next power-on or reset.</summary>
    MachineConfiguration Configuration { get; }

    /// <summary>What the running machine was built from; null while powered off.</summary>
    MachineConfiguration? ActiveConfiguration { get; }

    /// <summary>Stores the configuration and raises PropertyChanged(Configuration); false for a board outside the catalog.
    /// Errors from the validator do not block storing, only starting.</summary>
    bool SetConfiguration(MachineConfiguration configuration);
}
```

`src/WpfApp4.Abstractions/Services/Expansions/ConfigurationExpansions.cs` (most do `ExpansionSet`):

```csharp
namespace WpfApp4.Services;

public static class ConfigurationExpansions
{
    public static IReadOnlyList<ExpansionDefinition<THost>> Definitions<THost>(ConfigurationCatalog catalog)
        where THost : IEmulatorConfigurationController =>
        [.. catalog.Components.Select(card => new ExpansionDefinition<THost>(
            new ExpansionInfo(catalog.MachineId, card.Id, card.OriginalName ?? card.Code, Bus(card),
                ExpansionScope.Configuration, ResetsMachine: true, NameKey: card.Caption),
            host => host.Configuration.Has(card.Id),
            (host, on) => (on ? Place(catalog, host.Configuration, card) : Remove(host.Configuration, card)) is { } next
                && host.SetConfiguration(next),
            host => UnavailableKey(catalog, host, card)))];

    /// <summary>First free slot that fits, default jumpers; the same configuration when the card is already there.</summary>
    public static MachineConfiguration? Place(ConfigurationCatalog catalog, MachineConfiguration c, ComponentDescriptor card);

    /// <summary>Null when the card is absent twice or more, or built into the board.</summary>
    public static MachineConfiguration? Remove(MachineConfiguration c, ComponentDescriptor card);

    // Pc_Unavailable_Board | _NoFreeSlot | _Exclusive | _Requires | _Conflict | _BuiltIn, or null:
    // trial Place + ConfigurationValidator, the first error code mapped to an argument-free key.
    private static string? UnavailableKey<THost>(ConfigurationCatalog catalog, THost host, ComponentDescriptor card)
        where THost : IEmulatorConfigurationController;

    private static ExpansionBus Bus(ComponentDescriptor card) => card.RequiredBus switch
    {
        SlotBus.Mca => ExpansionBus.Mca,
        null => ExpansionBus.Internal,
        _ => ExpansionBus.Isa,
    };
}
// ExpansionInfo.cs, addytywnie: enum ExpansionScope { Copy, MachineType, Configuration }; ExpansionBus { ..., Isa, Mca }
// Moduł PC: services.AddSingleton(PcCatalogs.Xt); services.AddExpansions(ConfigurationExpansions.Definitions<PcXtViewModel>(PcCatalogs.Xt));
```

Katalog jest danymi (rekordy typów współdzielonych), a delegaty żyją tylko w `ExpansionDefinition<THost>` w ALC
modułu, tak jak w pilocie MSX (`MsxExpansions.cs`). Host widzi `ConfigurationCatalog` i `ExpansionInfo`.

## 7. Wpływ na plan rozszerzeń deklaratywnych (zadania 5-12)

- **`ExpansionSet`, `ExpansionDefinition`, `AddExpansions`: bez zmian.** `CopyExpansionIds` filtruje `Scope == Copy`
  (`ExpansionSet.cs:13-14`), więc karty PC nie trafiają do `MachineSetting.Expansions`. Zadanie 4 (strażnicy): bez
  zmian. PC wypisuje wszystkie karty katalogu, a id kart (`fdc-hdc-at`, `sb`, `multiio`) są w kebab-case.
- **Zadanie 5**: `ExpansionDescriptions.Describe` przy `Scope == Configuration` dopisuje „see machine_configure” i
  przyjmuje też `ConfigurationCatalog` do opisu `machine_configure`. Kolejność: zadanie 5 przed K5.
- **Zadania 6-10 i 12**: bez zmian i bez zależności. **Zadanie 11**: pole `expansions` checklisty PC powstaje
  dopiero z modułem T11. Do `AGENTS.md` dochodzi linia „karta PC = wpis w `PcCards` + fabryka w module”.
- **Decyzja 3** zostaje rozstrzygnięta: szkielet zostaje i jest używany, a usunięcie kafelków to D1.

## 8. Plan wdrożenia (dla tańszego modelu)

Każde zadanie to osobny commit z zielonym buildem. Weryfikacja:

```powershell
dotnet build WpfApp4.slnx --nologo -v minimal
dotnet test WpfApp4.slnx --no-build --nologo -v minimal --filter "FullyQualifiedName~<Filtr>"
```

Na końcu każdego zadania: pełne `dotnet test WpfApp4.slnx --no-build --nologo -v minimal`. Wycofanie: `git revert`
commita (przy nowych projektach usuwa też wpis w `WpfApp4.slnx`). K1-K3 nie potrzebują CPU x86, ROM-u ani uruchomionej
aplikacji. Kopie z `wpf-app`: przestrzeń nazw `WpfApp.` zamienić na `WpfApp4.`, a w wpfApp4 niczego istniejącego nie
nadpisywać (zasada 1 z `docs/import/README.md`).

**K1. Walidator i katalog w kontraktach** (kopia + zmiany). Pliki: `MachineConfigurationContracts.cs` (zmiany z §6);
nowe `ConfigurationCatalog.cs`, `ConfigurationValidator.cs` (kopia `wpf-app .../ConfigurationValidator.cs` z
poprawkami 1-4 z §3, kod `instance-limit` przy `count > MaxInstances`), `PlacedSettings.cs` (część zworkowa) w
`src/Emulation/WpfApp4.Emu.Abstractions/Configuration/Machines/`. Nowy projekt testów
`tests/Emulation/WpfApp4.Emu.Abstractions.Tests` (csproj jak `WpfApp4.Emu.Machines.Apple1.Tests`, wpis w `.slnx`) z
`ValidatorTests.cs`. Mały katalog testowy w kodzie testu: płyta XT (3× ISA8), płyta AT (2× ISA16 + 1× ISA8), karty
`cga`/`ega` (grupa `video`), `serial` (zworka `port`, `MaxInstances: 2`), `sb`, `ne2000` (ISA16), `widget` (`Requires:
["serial"]`), `fdc` ze złączem `driveA`. Testy: `IoOverlap_TwoSerialsOnSameAddress`, `IrqConflict_SbIrq7VsParallelIrq7`,
`DmaConflict_SameChannel`, `MemoryOverlap_CgaAndEga`, `SlotOccupied_SecondCard`, `BusMismatch_Isa16CardInIsa8Slot`,
`EightBitCardFitsIsa16Slot`, `ExclusiveGroup_TwoVideoCards`, `Requires_MissingComponent`, `BoardMismatch`,
`InstanceLimit_ThirdSerial`, `JumperValue_OutsideOptions`, `NoJumperEntry_UsesDefault`, `Attachment_KindAndPoint`,
`ValidConfiguration_HasNoIssues`. Na wzór `wpf-app` `ConfigurationValidatorTests.cs` i `JumperValidationTests.cs`.
Filtr: `WpfApp4.Emu.Abstractions.Tests`. Wycofanie: revert.

**K2. Katalog PC** (dane kopiowane, nowy kod tylko w przeliczeniu `Boards`). Nowy projekt
`src/Emulation/WpfApp4.Emu.Machines.Pc.Configuration` (`net10.0`, referencja do `Emu.Abstractions`): `CardIds.cs`
(kopia; stałe wskazujące `PcTileIds` wpisać literałem), `AttachmentIds.cs` (kopia), `PcCards.cs` (z `ComponentCatalog.cs:64-252`: `Caption`/`Description` → klucze `Pc_Card_*`,
`OriginalName` z `Real`, zworki z `JumperDefinitions`, AdLib/FDC/HDC/Covox jako zasoby lub zworki, `Boards` jawne),
`PcAttachments.cs` (z `AttachmentCatalog.cs:37-56`, `SettingKeys` z `PlacedSettings.cs:112-124`), `PcBoards.cs` (z
sekcji `board` w 9 plikach `wpf-app/machines/pc/*/machine.json`), `PcCatalogs.cs` (`Xt`, `At`, `Ps2`, `Pc386` jako
`ConfigurationCatalog` z płytami rodziny; podział D4). Klucze `Pc_*` w `src/WpfApp4/Resources/Strings.resx` i
`Strings.pl.resx`. Oba nowe projekty trafiają do `.slnx`. Testy w
`tests/Emulation/WpfApp4.Emu.Machines.Pc.Configuration.Tests/PcCatalogTests.cs`:
`CompatibleWith_MatchesWpfAppExclusionTable` (oczekiwane listy id wpisane w teście z `ComponentCatalog.cs:143-176`),
`EveryJumperDefaultIsOneOfItsOptions`, `TextKeysExistInBothResx` (wzór `ExpansionCatalogTests.Catalog_NameKeysExistInBothResx`),
`IdsAreKebabCase`, `Ne2000OnlyOnIsa16Boards`. Filtr: `PcCatalogTests`.

**K3. Plik, presety, wersja** (kopia + nowy kod limitów). `ConfigurationFile.cs` w `Emu.Abstractions` (z
`wpf-app ConfigurationFile.cs`, bez `ConfigurationMigration`), 18 presetów jako `EmbeddedResource` w
`Pc.Configuration/Presets/`, `PcPresets.cs` (odczyt zasobów, `Presets` w katalogach), klucze `PcPreset_<id>`. Testy:
`ConfigurationFileTests` (`RoundTrip`, `Schema1_RejectedWithHint`, `Schema3_RejectedAsNewer`, `Oversize_Rejected`,
`MissingField_NamesIt`, `Write_IsAtomic`) i `PcPresetTests` (`EveryPreset_IsValidWithoutIssues`,
`EveryPreset_HasResxName`, `Preset5160_RoundTripsUnchanged`). Filtr: `ConfigurationFileTests|PcPresetTests`.

**K4. Kontrakt i zapis kopii** (nowy kod). `EmulatorExtensionContracts.cs`: `IEmulatorConfigurationController`.
`UserSettings.cs:8`: pole `Configuration`. `MachineInstances.cs`: odtwarzanie po profilu (`:161-174`), zapis przy
`PropertyChanged(nameof(Configuration))` (wzór `:245-256`), `SaveAsync` przenosi pole (`:264`). Testy w
`tests/WpfApp4.Tests/MachineInstancesTests.cs` z fałszywym VM: `Configuration_SavedPerCopy_AndRestoredAfterProfile`,
`LegacySettingWithoutConfiguration_StillLoads`, `CorruptConfiguration_IsLoggedAndKept`. Filtr: `MachineInstancesTests`.

**K5. Most do `ExpansionSet`** (nowy kod, po zadaniu 5 planu rozszerzeń). `ExpansionInfo.cs`: `ExpansionScope.Configuration`,
`ExpansionBus.Isa/Mca`. Nowy `ConfigurationExpansions.cs`. Klucze `Pc_Unavailable_*` (pl/en). Testy
`tests/WpfApp4.Abstractions.Tests/ConfigurationExpansionsTests.cs` (fałszywy host i mały katalog w teście, jak w K1):
`Attach_PlacesInFirstFreeFittingSlot_AndResetsOnce`, `Expansions_ListEveryCard_OtherBoardUnavailable`,
`Attach_WhenItWouldConflict_IsUnavailableWithReason`, `Detach_TwoInstances_ReturnsFalse`, `Detach_PlanarIsBuiltIn`,
`CopyExpansionIds_ExcludeConfigurationScope`. Do `ExpansionDescriptions` dopisek „see machine_configure”. Filtr:
`ConfigurationExpansionsTests|ExpansionDescriptions`.

**K6. MCP `machine_configure`** (nowy kod). `McpServerHostedService.cs`: schemat narzędzia, `HandleMachineConfigure`
(przez `RunOnUiAsync` jak `emulator_control`), pole `configuration` w statusie. Nowy
`src/WpfApp4/Services/Mcp/ConfigurationPayload.cs` (czysta funkcja: karty, zasoby hex, `issues` z
`ConfigIssue_<code>`). Klucze `ConfigIssue_*`. Testy w `McpServerTests.cs` z fałszywym kontrolerem:
`MachineConfigure_Get_ListsCardsResourcesAndIssues`, `MachineConfigure_Set_StoresInvalidAndReportsResetPending`,
`MachineConfigure_Apply_RefusesErrorsWithFirstThree`, `MachineConfigure_OnMachineWithoutLayer_NamesInterface`,
`MachineConfigure_UnknownBoard_ListsAllowed`; `ConfigurationPayloadTests.Resources_AreHexRanges`. Filtr:
`McpServerTests|ConfigurationPayload`. Weryfikacja w działającej aplikacji przyjdzie dopiero z modułem T11.

**K7. Dokumentacja** (bez kodu). `AGENTS.md`: `machine_configure` na liście narzędzi. Akapit w
`docs/emulation/machines-roadmap.md`. W [projekcie deklaratywnych rozszerzeń](2026-12-02-declarative-extensions-design.md) decyzja 3 oznaczona jako rozstrzygnięta.

**Później, jawnie poza tym planem** (konsumenci warstwy): T10 (CPU 8086/8087), T11 (rdzeń XT: moduł implementuje
`IEmulatorConfigurationController`, mapper przepisany na pętlę, fabryki per karta z testem
`Catalog_EveryCardHasFactory`, montaż obrazów przez MediaLocks, `BoardSwitches`), T12 (karty po jednej: podniesienie
`MaxInstances` tylko razem z fabryką), T14-T16 (katalogi `At`/`Ps2`/`Pc386` już istnieją, dochodzą fabryki), T17
(projektant WPF na `ConfigurationCatalog` i `IConfigurationStore`, biblioteka profili, D1).

## 9. Ryzyka

- **Kopia z poprawkami to nie mechaniczna zmiana nazw** (klucze resx, jawne `Boards`, zworki zamiast schematów). K2
  porównuje wynik z tabelą `wpf-app`, a resx (około 100 kluczy × 2) pilnuje test istnienia kluczy.
- **Walidator przepuści coś, czego maszyna nie zbuduje.** Chronią przed tym `MaxInstances` i test fabryk w T11.
- **Pomyłka ALC**: typ katalogu w projekcie PC jest dla hosta niewidoczny. W T11 test w stylu `ExpansionCatalogTests`
  rozwiązuje `ConfigurationCatalog` z providera hosta.
- **Dwie semantyki**: `set_expansion` resetuje od razu, `set` tylko zapisuje. Mówią to opisy, a status ma `resetPending`.
- **Brak lub blokada obrazu z presetu** daje pusty napęd i powiadomienie (T11), nigdy błąd startu.
- **JSON w polu `settings.json`** jest mniej czytelny przy ręcznej edycji, za to nie ma drugiego pliku (D2).

## 10. Decyzje otwarte (z rekomendacją)

1. **D1. Usunąć warstwę kafelków** (`IHardwareTile`, `HardwareTile`, `SwitchHardwareTile`, `ConfigurableTile`,
   `DeviceConfigStore`, `IDeviceConfigSchema` i pochodne, `PcTileIds`, `ActiveConfigurationSelection`, `BoardSection`
   w Runtime)? Rekomendacja: **tak, po T12**, osobnym commitem, gdy grep potwierdzi zero użyć. Do tego czasu leżą
   nietknięte.
2. **D2. Gdzie zapisywać konfigurację kopii?** Rekomendacja: **pole tekstowe w `MachineSetting`** (jeden plik, atomowy
   zapis istniejącą usługą). Alternatywa to plik `configurations/<machineId>.json` per kopia.
3. **D3. Migracja `schema: 1` z `wpf-app`?** Rekomendacja: **nie przenosić** (`ConfigurationMigration`, 89 linii).
   `wpf-app` sam planował ją usunąć (rewizja 4), a wszystkie 18 presetów ma `schema: 2`. Plik ze schematem 1 dostaje
   komunikat z obejściem.
4. **D4. Jeden moduł PC czy moduł na rodzinę?** Rekomendacja: **moduł na rodzinę**, zgodnie z planem importu (XT, AT,
   PS/2, 386), każdy ze swoim `ConfigurationCatalog` (wspólne `PcCards`). Profile = presety rodziny. Warstwa działa
   też z jednym modułem, więc decyzję można odłożyć do T11.
5. **D5. `machine_configure set` jako pełna zamiana czy operacje (`place`, `jumper`, `attach`)?** Rekomendacja:
   **pełna zamiana** plus `set_expansion` do szybkich przełączeń. Operacje dodać, jeśli agenci MCP będą mieli kłopot z
   edycją JSON.
