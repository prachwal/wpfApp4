using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Abstractions.Media;
using WpfApp4.Emu.Machines.Configurations;
using WpfApp4.Emu.Machines.Options;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Definitions;

/// <summary>
/// Kontrakt maszyny: jedyny punkt wejścia konfiguracji. Każdy emulator ma własną implementację
/// (<see cref="MachineDefinition"/>), wspólny profil JSON (<c>machines/&lt;domena&gt;/&lt;klucz&gt;/machine.json</c>) opisuje jego dane.
/// </summary>
public interface IMachineDefinition
{
    /// <summary>Klucz maszyny = nazwa katalogu profilu = podkatalog w <c>images/</c> (z wyjątkiem rodzin, zob. <see cref="ImageLibrary.MachineFolder"/>).</summary>
    string Key { get; }

    /// <summary>Nazwa dla użytkownika; musi być zgodna z polem <c>displayName</c> profilu JSON.</summary>
    string DisplayName { get; }

    BuiltMachine Create(MachineContext context);
}

/// <summary>
/// Szablon tworzenia maszyny: wczytaj profil JSON → zbuduj maszynę (<see cref="Build"/>) → zamontuj nośniki (<see cref="MountMedia"/>).
/// Podklasa opisuje tylko to, co różni emulator od pozostałych.
/// </summary>
public abstract class MachineDefinition(string key, string displayName) : IMachineDefinition
{
    public string Key { get; } = key;

    public string DisplayName { get; } = displayName;

    /// <summary>Czy wybór RAM/zegara z panelu jest nakładany na profil (maszyny budowane z regionów profilu); PC czyta wybór sam.</summary>
    protected virtual bool ApplySelection => true;

    public BuiltMachine Create(MachineContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var profile = LoadProfile(context);
        var built = Build(context, profile);
        MountMedia(context, profile, built);
        return built;
    }

    /// <summary>Klucze parametrów konfiguracji wspólne dla płyt bez gniazd: RAM w KiB i zegar CPU w Hz (wartość "" = z panelu).</summary>
    public const string RamParameter = "ram";
    public const string ClockParameter = "clock";

    protected virtual MachineProfile LoadProfile(MachineContext context)
    {
        var profile = context.LoadProfile(Key);
        if (!ApplySelection) return profile;
        return context.Selection.CapabilitiesFor(profile.Name) is { } capabilities ? capabilities.Apply(profile, Selected(context)) : profile;
    }

    /// <summary>Wybór sprzętu dla startu: panel (<see cref="MachineConfigSelection"/>), nadpisany jawnymi wartościami aktywnej konfiguracji.</summary>
    protected MachineConfig Selected(MachineContext context)
    {
        var config = context.Selection.Get(Key);
        if (ActiveConfiguration(context) is not { } active) return config;
        if (active.RamKb is { } ram) config = config with { RamKb = ram };
        if (active.ClockHz is { } clock) config = config with { ClockHz = clock };
        if (int.TryParse(active.Parameter(RamParameter), NumberStyles.None, CultureInfo.InvariantCulture, out var ramKb)) config = config with { RamKb = ramKb };
        if (long.TryParse(active.Parameter(ClockParameter), NumberStyles.None, CultureInfo.InvariantCulture, out var hz)) config = config with { ClockHz = hz };
        return FromParameters(config, active);
    }

    /// <summary>Parametry rodziny (np. model SID) → <see cref="MachineConfig"/>; domyślnie bez zmian.</summary>
    protected virtual MachineConfig FromParameters(MachineConfig config, MachineConfiguration active) => config;

    /// <summary>Bieżący wybór panelu jako wartości parametrów płyty (podpowiedź „z panelu: …” w konfiguratorze). Brak klucza = wartość nieznana.</summary>
    public virtual IReadOnlyDictionary<string, string> PanelParameters(MachineConfig panel, EmulationOptions options)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        if (panel.RamKb is { } ram) values[RamParameter] = ram.ToString(CultureInfo.InvariantCulture);
        if (panel.ClockHz is { } hz) values[ClockParameter] = hz.ToString(CultureInfo.InvariantCulture);
        return values;
    }

    protected abstract BuiltMachine Build(MachineContext context, MachineProfile profile);

    protected virtual void MountMedia(MachineContext context, MachineProfile profile, BuiltMachine built) { }

    protected MachineConfiguration? ActiveConfiguration(MachineContext context) =>
        context.Services.GetService<ActiveConfigurationSelection>()?.Get(Key);

    protected string? ResolveImage(MachineContext context, string? configured, string? profileDefault, string what, string optionName)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            var path = context.Images.Resolve(Key, configured);
            return File.Exists(path)
                ? path
                : throw new ProfileException($"Brak obrazu {what} maszyny '{Key}': '{path}' (Emulation:{optionName}). Połóż plik w '{context.Images.MachineDirectory(Key)}' albo podaj pełną ścieżkę.");
        }
        if (string.IsNullOrWhiteSpace(profileDefault)) return null;
        var defaultPath = context.Images.Resolve(Key, profileDefault);
        return File.Exists(defaultPath) ? defaultPath : null;
    }
}

/// <summary>Zależności potrzebne definicjom przy tworzeniu maszyny (opcje, biblioteka obrazów, loader profili, wybór z panelu).</summary>
public sealed class MachineContext(IServiceProvider services)
{
    public IServiceProvider Services { get; } = services;

    public EmulationOptions Options { get; } = services.GetRequiredService<IOptions<EmulationOptions>>().Value;

    public ImageLibrary Images { get; } = services.GetRequiredService<ImageLibrary>();

    public MachineConfigSelection Selection { get; } = services.GetRequiredService<MachineConfigSelection>();

    public string RomDirectory => ResolveDirectory(Options.RomDirectory);

    public T Get<T>() where T : notnull => Services.GetRequiredService<T>();

    public MachineProfile LoadProfile(string key) =>
        Get<ProfileLoader>().Load(MachineProfilePaths.Resolve(ResolveDirectory(Options.ProfilesDirectory), key));

    /// <summary>Katalog bezwzględny bez zmian; względny jest szukany w górę od katalogu aplikacji i bieżącego (roms/, machines/).</summary>
    public static string ResolveDirectory(string configuredDirectory)
    {
        if (Path.IsPathRooted(configuredDirectory)) return configuredDirectory;
        foreach (var startDirectory in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
        {
            for (var directory = new DirectoryInfo(startDirectory); directory is not null; directory = directory.Parent)
            {
                var candidate = Path.Combine(directory.FullName, configuredDirectory);
                if (Directory.Exists(candidate)) return candidate;
            }
        }
        return Path.Combine(AppContext.BaseDirectory, configuredDirectory);
    }
}
