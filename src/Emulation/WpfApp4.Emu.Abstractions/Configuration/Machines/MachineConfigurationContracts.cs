namespace WpfApp4.Emu.Abstractions.Configuration.Machines;

// Kontrakty konfiguracji maszyn: płyta główna (stała część) + karty i dodatki dobierane przez użytkownika.
// Opis i podział prac: docs/emulation/machine-configurations.md.

/// <summary>
/// Magistrala gniazda: karta 8-bitowa ISA pasuje do <see cref="Isa8"/> i <see cref="Isa16"/>, 16-bitowa ISA tylko do
/// <see cref="Isa16"/>, a Micro Channel (<see cref="Mca"/>) przyjmuje wyłącznie karty MCA.
/// </summary>
public enum SlotBus { Isa8, Isa16, Mca }

public enum ComponentCategory { Video, Sound, Storage, Floppy, Serial, Parallel, Coprocessor, Timing, Network, Misc }

/// <summary>Gniazdo rozszerzeń płyty głównej.</summary>
public sealed record SlotSpec(string Id, SlotBus Bus, string Label);

/// <summary>
/// Odświeżanie DRAM kradnące magistralę (IBM PC/XT: PIT kanał 1 → DMA kanał 0). Okres NIE jest w profilu: wynika z przeładowania
/// kanału 1 PIT, który BIOS (lub program) zaprogramował (XT BIOS: 18 → 72 takty CPU). <see cref="StealClocks"/> to nominalna
/// wartość zapasowa (takty CPU zajęte przez cykl odświeżania); rzeczywista strata zależy od arbitrażu HOLD/HLDA.
/// </summary>
public sealed record DramRefreshTiming(bool Enabled = false, int StealClocks = 4);

/// <summary>
/// Wait states CPU przy dostępie do pamięci CGA (B8000h–BBFFFh). Model: <c>off</c>, <c>average</c> (stała średnia na dostęp),
/// <c>slots</c> (faza zegara CGA). <see cref="Average"/> w taktach CPU.
/// </summary>
public sealed record CgaWaitTiming(string Model = "off", double Average = 0);

/// <summary>Sekcja <c>board.timing</c> profilu płyty: kalibracja modelu czasu (opis: docs/emulation/machine-configurations.md).</summary>
public sealed record BoardTiming(bool ExactPrefetch = false, DramRefreshTiming? DramRefresh = null, CgaWaitTiming? CgaWaitStates = null)
{
    public DramRefreshTiming DramRefreshOrOff => DramRefresh ?? new();
    public CgaWaitTiming CgaWaitOrOff => CgaWaitStates ?? new();
}

/// <summary>Stała część maszyny, czytana z sekcji <c>board</c> profilu <c>machines/&lt;klucz&gt;.json</c>.</summary>
public sealed record BoardSpec(string Key, string DisplayName, IReadOnlyList<SlotSpec> Slots,
    IReadOnlyList<int> RamKb, int DefaultRamKb, IReadOnlyList<long> ClocksHz, long DefaultClockHz,
    IReadOnlyList<ParameterSpec>? Parameters = null, IReadOnlyList<RomSetSpec>? RomSets = null, string? Family = null,
    IReadOnlyList<string>? Planar = null, BoardTiming? Timing = null, IReadOnlyList<string>? Onboard = null)
{
    /// <summary>Kalibracja czasu płyty; bez sekcji <c>timing</c> – model szybki, bez odświeżania i wait states.</summary>
    public BoardTiming TimingOrDefault => Timing ?? new();

    /// <summary>Opcje wbudowane (kafelki bez gniazda, np. <c>exacttiming</c>); płyta bez kafelka działa z wartością z <c>timing</c>.</summary>
    public IReadOnlyList<string> OnboardList => Onboard ?? [];

    /// <summary>Elementy wbudowane w płytę (np. układy PS/2 Model 30): zawsze obecne w konfiguracji, bez gniazda, nie do usunięcia.</summary>
    public IReadOnlyList<string> PlanarList => Planar ?? [];

    /// <summary>Parametry płyty bez gniazd (maszyny 8-bitowe): RAM, zestaw ROM, region, model SID… Płyta PC zwykle ma tylko gniazda.</summary>
    public IReadOnlyList<ParameterSpec> ParameterList => BoardParameters.List(this);

    public IReadOnlyList<RomSetSpec> RomSetList => RomSets ?? [];
}

public enum ParameterKind { Ram, RomSet, Clock, Model, Choice }

/// <summary>Opcja parametru (<see cref="Value"/> zapisywana w <see cref="MachineConfiguration.Parameters"/>).</summary>
public sealed record ParameterOption(string Value, string Label, string? Description = null);

/// <summary>
/// Opcje parametru z plików katalogu <c>roms/&lt;Directory&gt;</c> pasujących do <see cref="Pattern"/> (i rozmiaru <see cref="SizeBytes"/>, jeśli podany).
/// Dokładane do opcji statycznych z profilu; wartość opcji to ścieżka względem <c>roms/</c>.
/// </summary>
public sealed record ParameterFiles(string Directory, string Pattern = "*.rom", long? SizeBytes = null);

/// <summary>
/// Parametr płyty wybierany z listy (np. "ram": 8/16/32 KB, "romSet": original/open, "region": pal/ntsc, "sid": 6581/8580).
/// <see cref="DependsOn"/> – klucz parametru, od którego zależy dostępność (opcjonalnie, np. ram zależy od modelu).
/// <see cref="Files"/> – opcje dokładane z plików katalogu (np. "bios" płyty PC).
/// <see cref="Group"/> – zakładka okna (general, memory, video, audio, storage, advanced; brak = <see cref="ParameterGroup.Of"/>); <see cref="Help"/> – opis pod polem.
/// </summary>
public sealed record ParameterSpec(string Key, string Label, ParameterKind Kind, IReadOnlyList<ParameterOption> Options, string Default, string? DependsOn = null, ParameterFiles? Files = null, string? Group = null, string? Help = null);

/// <summary>Plik ROM w zestawie: rola (basic, kernal, chargen, editor…) i alternatywne ścieżki względem <c>roms/</c> (pierwsza istniejąca wygrywa).</summary>
public sealed record RomFileSpec(string Role, IReadOnlyList<string> Paths);

/// <summary>Zestaw ROM-ów maszyny (np. oryginalne ROM-y Commodore vs OpenROMs): konfiguracje wybierają go przez parametr z <see cref="ParameterKind.RomSet"/>.</summary>
public sealed record RomSetSpec(string Id, string Label, string? Description, IReadOnlyList<RomFileSpec> Files);

/// <summary>Dostępność zestawu na dysku: brakujące role nie blokują zapisu konfiguracji, ale blokują start (<c>romset-missing</c>).</summary>
public sealed record RomSetStatus(RomSetSpec Spec, bool IsAvailable, IReadOnlyList<string> Missing);

public interface IRomSetCatalog
{
    IReadOnlyList<RomSetStatus> Status(string boardKey);

    RomSetStatus? Check(string boardKey, string romSetId);
}

/// <summary>
/// Element do wyboru (karta albo dodatek): zgodność i ograniczenia. <see cref="RequiredBus"/> = null oznacza element bez gniazda
/// (gniazdo koprocesora, złącza płyty, opcja CPU). <see cref="ExclusiveGroup"/> – w grupie (np. "video") może być najwyżej jeden element.
/// <see cref="Boards"/> to jawna lista id płyt (pusta = żadna płyta). <see cref="Requires"/> – id elementów, które muszą być obecne (np. Covox wymaga lpt1).
/// <see cref="Caption"/> i <see cref="Description"/> to klucze resx (prefiks <c>Pc_</c>), nie tekst. <see cref="OriginalName"/> to nazwa oryginalna (literał).
/// <see cref="MaxInstances"/> – ile egzemplarzy (gniazd) maszyna umie zbudować (<c>instance-limit</c>).
/// </summary>
public sealed record ComponentDescriptor(string Id, ComponentCategory Category, string Code, string Caption, string Description,
    SlotBus? RequiredBus, string? ExclusiveGroup, IReadOnlyList<string> Boards, IReadOnlyList<string> Requires,
    IReadOnlyList<AttachmentPointSpec>? AttachmentPoints = null,
    ResourceSpec? Resources = null, IReadOnlyList<JumperSpec>? Jumpers = null, string? OriginalName = null, int MaxInstances = 1)
{
    public IReadOnlyList<AttachmentPointSpec> Points => AttachmentPoints ?? [];

    public IReadOnlyList<JumperSpec> JumperList => Jumpers ?? [];
}

/// <summary>Zakres portów I/O (włącznie).</summary>
public sealed record IoRange(int Start, int End);

/// <summary>Zakres adresów pamięci fizycznej (włącznie), np. B8000–BFFFF pamięć obrazu CGA, C8000–C9FFF ROM kontrolera dysku.</summary>
public sealed record MemoryRange(int Start, int End);

/// <summary>Zasoby zajmowane przez kartę (lub wybraną opcję zworki): porty I/O, linia IRQ, kanał DMA, pamięć/ROM. null = nie używa.</summary>
public sealed record ResourceSpec(IReadOnlyList<IoRange>? Io = null, int? Irq = null, int? Dma = null, IReadOnlyList<MemoryRange>? Memory = null);

/// <summary>Opcja zworki/przełącznika karty; <see cref="Resources"/> – zasoby po wybraniu tej opcji (np. COM2: 2F8–2FF, IRQ3).</summary>
public sealed record JumperOption(string Value, string Label, ResourceSpec? Resources = null);

/// <summary>Zworka lub przełącznik DIP karty jak w oryginale (klucz = klucz w <see cref="PlacedComponent.Settings"/>); dozwolone tylko wymienione opcje.</summary>
public sealed record JumperSpec(string Key, string Label, IReadOnlyList<JumperOption> Options, string Default);

/// <summary>Pozycja podsumowania przełączników płyty (SW1/SW2 w XT, CMOS w AT) wyliczana z konfiguracji.</summary>
public sealed record SwitchSummaryItem(string Label, string Value);

public interface IBoardSwitches
{
    /// <summary>Opis ustawień przełączników płyty wynikających z konfiguracji (liczba stacji, typ monitora, 8087, RAM, wariant AT) tak, jak je odczyta BIOS.</summary>
    IReadOnlyList<SwitchSummaryItem> Describe(MachineConfiguration configuration);
}

/// <summary>Rodzaje portów/złączy kart, do których podpina się urządzenia (<see cref="AttachmentPointSpec.Kind"/>).</summary>
public static class AttachmentKinds
{
    public const string Floppy = "floppy";
    public const string HardDisk = "harddisk";
    public const string CdRom = "cdrom";
    public const string Serial = "serial";
    public const string Parallel = "parallel";
    public const string Game = "game";
    public const string Network = "network";
}

/// <summary>Złącze na karcie (np. „Stacja A:” kontrolera dyskietek, „COM1” karty szeregowej, „LPT1” karty drukarki).</summary>
/// <see cref="Devices"/> zawęża urządzenia do listy id (np. stacja A: planarnego FDC tylko 3,5" 720 KB); null = każde zgodnego rodzaju.
public sealed record AttachmentPointSpec(string Id, string Kind, string Label, IReadOnlyList<string>? Devices = null);

/// <summary>
/// Urządzenie podpinane do złącza karty (stacja 3,5" 1,44 MB, dysk twardy, mysz szeregowa, drukarka, Covox…).
/// <see cref="Cards"/> – id kart, do których pasuje (puste = każda karta ze złączem tego rodzaju).
/// </summary>
/// <see cref="SettingKeys"/> – dozwolone klucze <see cref="PlacedAttachment.Settings"/> (null = urządzenie bez ustawień).
public sealed record AttachmentDescriptor(string Id, string Kind, string Code, string Caption, string Description, IReadOnlyList<string> Cards,
    IReadOnlyList<string>? SettingKeys = null);

/// <summary>Urządzenie podpięte do złącza: id z katalogu i ustawienia (np. „image” – plik obrazu, „output” – plik wydruku).</summary>
public sealed record PlacedAttachment(string AttachmentId, IReadOnlyDictionary<string, string>? Settings = null);

/// <summary>Element w konfiguracji: opcjonalne gniazdo i ustawienia (port, IRQ, DMA… jako tekst, klucze jak w schemacie kafelka).</summary>
public sealed record PlacedComponent(string ComponentId, string? SlotId = null, IReadOnlyDictionary<string, string>? Settings = null,
    IReadOnlyDictionary<string, PlacedAttachment>? Attachments = null);

/// <summary>
/// Zapisywalny profil użytkownika: płyta + dobrane elementy (np. „XT z CGA i AdLib”). Wbudowane presety leżą w
/// <c>machines/configurations/**/*.json</c> (<see cref="BuiltIn"/>), własne w katalogu użytkownika.
/// </summary>
public sealed record MachineConfiguration(string Id, string Name, string BoardKey, IReadOnlyList<PlacedComponent> Components,
    bool BuiltIn = false,
    IReadOnlyDictionary<string, string>? Parameters = null)
{
    public const string RamParameter = "ram";
    public const string ClockParameter = "clock";

    /// <summary>Wartość parametru płyty (np. "romSet") albo <paramref name="fallback"/>, gdy konfiguracja jej nie ustawia.</summary>
    public string? Parameter(string key, string? fallback = null) =>
        Parameters is not null && Parameters.TryGetValue(key, out var value) ? value : fallback;

    public long? NumberParameter(string key) =>
        long.TryParse(Parameter(key), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var value) ? value : null;

    public MachineConfiguration WithNumberParameter(string key, long? value)
    {
        if (value is null) return this;
        Dictionary<string, string> parameters = Parameters is null ? [] : new(Parameters, StringComparer.Ordinal);
        parameters[key] = value.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return this with { Parameters = parameters };
    }

    /// <summary>Parametr profilu: podgląd klawiatury (wskaźnik klawiszy i bajtów do maszyny). Domyślnie wyłączony; włącza go wartość "on".</summary>
    public const string KeyboardMonitorParameter = "keyboardMonitor";

    public bool KeyboardMonitor => Parameter(KeyboardMonitorParameter) == "on";

    public PlacedComponent? Find(string componentId) =>
        Components.FirstOrDefault(item => string.Equals(item.ComponentId, componentId, StringComparison.OrdinalIgnoreCase));

    public bool Has(string componentId) => Find(componentId) is not null;
}

public enum ConfigurationIssueSeverity { Error, Warning }

/// <summary>Problem konfiguracji; <see cref="Code"/> jest stały (np. "slot-occupied", "bus-mismatch", "exclusive-group", "requires", "unknown-component", "board-mismatch", "resource-conflict", "attachment-unknown", "attachment-point", "attachment-kind", "attachment-card", "jumper-value", "io-overlap", "irq-conflict", "dma-conflict", "memory-overlap", "parameter-unknown", "parameter-value", "romset-unknown", "romset-missing", "planar-required").</summary>
/// <see cref="Args"/> – identyfikatory i wartości (invariant, bez tekstu UI); host składa komunikat z resx <c>ConfigIssue_&lt;code&gt;</c>.
public sealed record ConfigurationIssue(ConfigurationIssueSeverity Severity, string Code, IReadOnlyList<string> Args, string? ComponentId = null, string? SlotId = null, string? ParameterKey = null);

public sealed record ConfigurationValidation(IReadOnlyList<ConfigurationIssue> Issues)
{
    public bool IsValid => Issues.All(issue => issue.Severity != ConfigurationIssueSeverity.Error);
}

public interface IBoardCatalog
{
    IReadOnlyList<BoardSpec> All { get; }

    BoardSpec? Find(string key);
}

public interface IComponentCatalog
{
    IReadOnlyList<ComponentDescriptor> All { get; }

    ComponentDescriptor? Find(string id);

    /// <summary>Elementy pasujące do płyty (pole <see cref="ComponentDescriptor.Boards"/>); kolejność jak w katalogu.</summary>
    IReadOnlyList<ComponentDescriptor> CompatibleWith(string boardKey);
}

public interface IAttachmentCatalog
{
    IReadOnlyList<AttachmentDescriptor> All { get; }

    AttachmentDescriptor? Find(string id);

    /// <summary>Urządzenia, które można podpiąć do złącza <paramref name="pointId"/> karty <paramref name="cardId"/> (rodzaj złącza + pole <see cref="AttachmentDescriptor.Cards"/>).</summary>
    IReadOnlyList<AttachmentDescriptor> CompatibleWith(string cardId, string pointId);
}

public interface IConfigurationValidator
{
    /// <summary>Sprawdza gniazda (zajęte, szerokość), grupy wyłączności, wymagania, zgodność z płytą i konflikty zasobów (porty/IRQ/DMA).</summary>
    ConfigurationValidation Validate(MachineConfiguration configuration);

    /// <summary>Przed startem sprawdza również dostępność wybranego zestawu ROM.</summary>
    ConfigurationValidation ValidateForStart(MachineConfiguration configuration, IRomSetCatalog romSets);
}

/// <summary>Wbudowane presety + profile użytkownika; zapis atomowy, wbudowanych nie da się zmienić ani usunąć.</summary>
public interface IConfigurationStore
{
    IReadOnlyList<MachineConfiguration> All { get; }

    MachineConfiguration? Find(string id);

    /// <summary>Zapisuje profil użytkownika (id z <see cref="MachineConfiguration.Id"/>); próba nadpisania presetu rzuca <see cref="InvalidOperationException"/>.</summary>
    void Save(MachineConfiguration configuration);

    void Delete(string id);

    /// <summary>Wolne id (slug z nazwy, z numerem przy kolizji).</summary>
    string NewId(string name);

    event Action? Changed;
}
