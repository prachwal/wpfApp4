using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines;

/// <summary>Opcja zegara CPU: wartość w Hz i etykieta dla użytkownika.</summary>
public sealed record ClockOption(long Hz, string Label);

/// <summary>Blok pamięci do włączenia (maska bitowa specyficzna dla maszyny, np. bloki RAM VIC-20) i jego opis.</summary>
public sealed record RamBlockOption(int Flag, string Label);

/// <summary>
/// Co można wybrać dla maszyny: wielkość RAM (KiB; pusta lista = stała) i zegar CPU (jedna pozycja = stały).
/// <paramref name="RamRegionStart"/> wskazuje region RAM w profilu, którego długość zmienia wybór (null = RAM nie jest regionem profilu).
/// Tabele opisów dostarczają rodziny maszyn (<see cref="IMachineFamily.Capabilities"/>).
/// </summary>
public sealed record MachineCapabilities(string Key, IReadOnlyList<int> RamKb, int DefaultRamKb, uint? RamRegionStart,
    IReadOnlyList<ClockOption> Clocks, long DefaultClockHz, IReadOnlyList<RamBlockOption>? RamBlocks = null)
{
    public static ClockOption Mhz(long hz, string label) => new(hz, label);

    public static ClockOption[] Clock(params ClockOption[] options) => options;

    public bool HasRamChoice => RamKb.Count > 1;
    public bool HasRamBlockChoices => RamBlocks is { Count: > 0 };

    public bool HasClockChoice => Clocks.Count > 1;

    /// <summary>
    /// Opis z wartościami domyślnymi z profilu JSON: domyślny RAM to długość regionu RAM spod <see cref="RamRegionStart"/>, a domyślny zegar to <c>cpuClockHz</c> profilu
    /// (wartość spoza listy jest do niej dopisywana). Pola, których profil nie ustala (np. maszyny budowane kodem), zostają z opisu w kodzie.
    /// </summary>
    public MachineCapabilities WithProfileDefaults(MachineProfile profile)
    {
        var ramKb = DefaultRamKb;
        var ramOptions = RamKb;
        if (RamRegionStart is { } start && profile.Memory.FirstOrDefault(region => region.Kind == "ram" && region.Start == start) is { } region && region.Length % 1024 == 0)
        {
            ramKb = (int)(region.Length / 1024);
            if (!ramOptions.Contains(ramKb)) ramOptions = [.. ramOptions.Append(ramKb).Order()];
        }
        var clock = DefaultClockHz;
        var clocks = Clocks;
        if (profile.CpuClockHz > 0 && Clocks.Any(option => option.Hz == profile.CpuClockHz)) clock = profile.CpuClockHz;
        return this with { DefaultRamKb = ramKb, RamKb = ramOptions, DefaultClockHz = clock, Clocks = clocks };
    }

    /// <summary>Zastosowanie wyboru do profilu z JSON (maszyny budowane z profilu): zegar CPU (urządzenia zachowują zegar z profilu) i długość regionu RAM.</summary>
    public MachineProfile Apply(MachineProfile profile, MachineConfig config)
    {
        if (config.ClockHz is { } clock && clock != profile.CpuClockHz && Clocks.Any(option => option.Hz == clock))
            profile = profile with { CpuClockHz = clock, DeviceClockHz = profile.DeviceClockHz ?? profile.CpuClockHz };
        if (config.RamKb is { } ram && RamRegionStart is { } start && RamKb.Contains(ram))
        {
            var length = (uint)ram * 1024;
            profile = profile with { Memory = [.. profile.Memory.Select(region => region.Kind == "ram" && region.Start == start ? region with { Length = length } : region)] };
        }
        return profile;
    }
}

/// <summary>
/// Wybór użytkownika: wielkość RAM i zegar CPU wspólne dla wszystkich maszyn oraz opcje specyficzne dla rodziny (<see cref="Extras"/>;
/// np. model SID i rewizja VIC dla C64, bloki RAM VIC-20, model Plus/4). Rodzina udostępnia je jako typowane właściwości rozszerzające
/// (<c>C64MachineConfigExtensions</c> itd.), więc kontrakt nie zna typów żadnej rodziny.
/// </summary>
public sealed record MachineConfig(int? RamKb = null, long? ClockHz = null, IReadOnlyDictionary<string, object>? Extras = null)
{
    /// <summary>Opcja rodziny o danym kluczu (null, gdy nieustawiona).</summary>
    public T? Extra<T>(string key) where T : struct =>
        Extras is not null && Extras.TryGetValue(key, out var value) && value is T typed ? typed : null;

    /// <summary>Kopia z ustawioną (lub, dla null, usuniętą) opcją rodziny.</summary>
    public MachineConfig WithExtra(string key, object? value)
    {
        var map = Extras is null ? new Dictionary<string, object>(StringComparer.Ordinal) : new Dictionary<string, object>(Extras, StringComparer.Ordinal);
        if (value is null) map.Remove(key);
        else map[key] = value;
        return this with { Extras = map.Count == 0 ? null : map };
    }

    public bool Equals(MachineConfig? other) =>
        other is not null && RamKb == other.RamKb && ClockHz == other.ClockHz
        && (Extras?.Count ?? 0) == (other.Extras?.Count ?? 0)
        && (Extras is null || Extras.All(pair => other.Extras!.TryGetValue(pair.Key, out var value) && Equals(pair.Value, value)));

    public override int GetHashCode() => HashCode.Combine(RamKb, ClockHz, Extras?.Count ?? 0);
}

/// <summary>Wybór sprzętu per maszyna dla kolejnego uruchomienia; GUI ustawia go przed startem, fabryki maszyn czytają go przy tworzeniu.</summary>
/// <param name="profileLookup">Profil JSON maszyny (domyślny RAM i zegar).</param>
/// <param name="capabilitiesLookup">Opis możliwości maszyny dostarczany przez rodziny (<see cref="IMachineFamily.Capabilities"/>).</param>
public sealed class MachineConfigSelection(Func<string, MachineProfile?>? profileLookup = null, Func<string, MachineCapabilities?>? capabilitiesLookup = null)
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, MachineConfig> _configs = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Możliwości maszyny z domyślnym RAM i zegarem wziętymi z jej profilu JSON (bez profilu: opis z kodu).</summary>
    public MachineCapabilities? CapabilitiesFor(string key)
    {
        var capabilities = capabilitiesLookup?.Invoke(key);
        if (capabilities is null || profileLookup is null) return capabilities;
        try { return profileLookup(key) is { } profile ? capabilities.WithProfileDefaults(profile) : capabilities; }
        catch (Exception exception) when (exception is IOException or ProfileException) { return capabilities; }
    }

    public MachineConfig Get(string key) => _configs.TryGetValue(key, out var config) ? config : new MachineConfig();

    public void Set(string key, MachineConfig config) => _configs[key] = config ?? new MachineConfig();

    /// <summary>Profil z nałożonym wyborem użytkownika (profil bez opisu możliwości wraca bez zmian).</summary>
    public MachineProfile Apply(MachineProfile profile) =>
        CapabilitiesFor(profile.Name) is { } capabilities ? capabilities.Apply(profile, Get(profile.Name)) : profile;
}
