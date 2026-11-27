using System.Text.Json;
using System.Text.Json.Serialization;
using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Emu.Runtime.Profiles;

public sealed class ProfileLoader
{
    private readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true, Converters = { new JsonStringEnumConverter() } };

    public MachineProfile Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        try
        {
            var profile = JsonSerializer.Deserialize<MachineProfile>(File.ReadAllText(path), JsonOptions)
                ?? throw new ProfileException($"Profil '{path}' jest pusty.");
            Validate(profile);
            return profile;
        }
        catch (JsonException exception)
        {
            throw new ProfileException($"Nie można odczytać profilu '{path}': {exception.Message}", exception);
        }
    }

    public MachineProfile Parse(string json)
    {
        try
        {
            var profile = JsonSerializer.Deserialize<MachineProfile>(json, JsonOptions)
                ?? throw new ProfileException("Profil jest pusty.");
            Validate(profile);
            return profile;
        }
        catch (JsonException exception)
        {
            throw new ProfileException($"Nie można odczytać profilu JSON: {exception.Message}", exception);
        }
    }

    internal static void Validate(MachineProfile profile)
    {
        if (string.IsNullOrWhiteSpace(profile.Name)) throw new ProfileException("Profil: pole Name jest wymagane.");
        if (string.IsNullOrWhiteSpace(profile.Cpu)) throw new ProfileException($"Profil '{profile.Name}', pole Cpu jest wymagane.");
        if (profile.CpuClockHz <= 0) throw new ProfileException($"Profil '{profile.Name}', pole CpuClockHz musi być dodatnie.");
        if (profile.Memory is null || profile.Devices is null || profile.Ports is null)
            throw new ProfileException($"Profil '{profile.Name}' musi zawierać pola Memory, Devices i Ports.");
        if (profile.Memory.Any(static item => item is null))
            throw new ProfileException($"Profil '{profile.Name}', pole Memory nie może zawierać null.");
        if (profile.Devices.Any(static item => item is null))
            throw new ProfileException($"Profil '{profile.Name}', pole Devices nie może zawierać null.");
        if (profile.Ports.Any(static item => item is null))
            throw new ProfileException($"Profil '{profile.Name}', pole Ports nie może zawierać null.");

        var regions = profile.Memory.OrderBy(static item => item.Start).ToArray();
        for (var i = 0; i < regions.Length; i++)
        {
            var item = regions[i];
            if (item.Length == 0 || (ulong)item.Start + item.Length > (1UL << 24))
                throw new ProfileException($"Profil '{profile.Name}', pole Memory[{i}] ma nieprawidłowy zakres.");
            if (i > 0 && (ulong)regions[i - 1].Start + regions[i - 1].Length > item.Start)
                throw new ProfileException($"Profil '{profile.Name}', pole Memory zawiera nakładające się regiony.");
            if (item.Kind is not ("ram" or "rom" or "device"))
                throw new ProfileException($"Profil '{profile.Name}', pole Memory[{i}].Kind ma nieznaną wartość '{item.Kind}'.");
            if (item.Kind == "rom" && string.IsNullOrWhiteSpace(item.Rom))
                throw new ProfileException($"Profil '{profile.Name}', pole Memory[{i}].Rom jest wymagane dla ROM.");
        }

        if (profile.Devices.Any(static d => string.IsNullOrWhiteSpace(d.Type) || string.IsNullOrWhiteSpace(d.Name)))
            throw new ProfileException($"Profil '{profile.Name}', pole Devices wymaga Type i Name.");
        if (profile.Devices.Select(static d => d.Name).Distinct(StringComparer.Ordinal).Count() != profile.Devices.Count)
            throw new ProfileException($"Profil '{profile.Name}', pole Devices zawiera powtórzoną nazwę.");
        foreach (var device in profile.Devices)
        {
            if (device.Start.HasValue != device.Length.HasValue)
                throw new ProfileException($"Profil '{profile.Name}', urządzenie '{device.Name}' musi określać jednocześnie Start i Length.");
            if (device.Length is 0 || (device.Start is { } start && device.Length is { } length && (ulong)start + length > (1UL << 24)))
                throw new ProfileException($"Profil '{profile.Name}', urządzenie '{device.Name}' ma nieprawidłowy zakres pamięci.");
        }
        var mappedDevices = profile.Devices.Where(static device => device.Start.HasValue).OrderBy(static device => device.Start).ToArray();
        for (var i = 0; i < mappedDevices.Length; i++)
        {
            var device = mappedDevices[i];
            if (!regions.Any(region => region.Kind == "device" && region.Start == device.Start && region.Length == device.Length))
                throw new ProfileException($"Profil '{profile.Name}', urządzenie '{device.Name}' ma zakres pamięci bez odpowiadającego regionu Memory typu device.");
            if (i > 0 && (ulong)mappedDevices[i - 1].Start!.Value + mappedDevices[i - 1].Length!.Value > device.Start)
                throw new ProfileException($"Profil '{profile.Name}', urządzenia zawierają nakładające się zakresy pamięci.");
        }
        foreach (var region in regions.Where(static region => region.Kind == "device"))
            if (mappedDevices.Count(device => device.Start == region.Start && device.Length == region.Length) != 1)
                throw new ProfileException($"Profil '{profile.Name}', region Memory urządzenia musi wskazywać dokładnie jeden DeviceSpec z tym samym Start/Length.");
        var deviceNames = profile.Devices.Select(static device => device.Name).ToHashSet(StringComparer.Ordinal);
        if (profile.Ports.Any(port => string.IsNullOrWhiteSpace(port.Device) || !deviceNames.Contains(port.Device)))
            throw new ProfileException($"Profil '{profile.Name}', pole Ports wskazuje nieznane urządzenie.");
        if (profile.Ports.Any(static p => p.Count == 0 || (uint)p.Start + p.Count > (p.DecodeLowByte ? 256u : 65536u)))
            throw new ProfileException($"Profil '{profile.Name}', pole Ports zawiera nieprawidłowy zakres.");
        var ports = profile.Ports.OrderBy(static p => p.Start).ToArray();
        for (var i = 1; i < ports.Length; i++)
            if ((uint)ports[i - 1].Start + ports[i - 1].Count > ports[i].Start)
                throw new ProfileException($"Profil '{profile.Name}', pole Ports zawiera nakładające się zakresy.");
        if (profile.Board is { } board) ValidateBoard(profile.Name, board);
    }

    private static void ValidateBoard(string name, BoardSection board)
    {
        if (board.Slots is null) throw new ProfileException($"Profil '{name}', sekcja board wymaga listy Slots.");
        if (board.Slots.Any(static slot => slot is null || string.IsNullOrWhiteSpace(slot.Id)))
            throw new ProfileException($"Profil '{name}', gniazdo board wymaga Id.");
        if (board.Slots.Select(static slot => slot.Id).Distinct(StringComparer.Ordinal).Count() != board.Slots.Count)
            throw new ProfileException($"Profil '{name}', sekcja board zawiera powtórzone id gniazda.");
        if (board.Slots.Any(static slot => slot.Bus is not ("isa8" or "isa16" or "mca")))
            throw new ProfileException($"Profil '{name}', gniazdo board ma nieznaną magistralę (dozwolone: isa8, isa16, mca).");
        if (board.RamKb?.Any(static kb => kb <= 0) == true)
            throw new ProfileException($"Profil '{name}', sekcja board: RamKb musi zawierać dodatnie wartości.");
        if (board.ClocksHz?.Any(static hz => hz <= 0) == true)
            throw new ProfileException($"Profil '{name}', sekcja board: ClocksHz musi zawierać dodatnie wartości.");
        if (board.RamKb is { Count: > 0 } ram && !ram.Contains(board.DefaultRamKb))
            throw new ProfileException($"Profil '{name}', sekcja board: DefaultRamKb nie należy do RamKb.");
        if (board.RamKb is not { Count: > 0 } && board.DefaultRamKb <= 0)
            throw new ProfileException($"Profil '{name}', sekcja board: DefaultRamKb musi być dodatnie.");
        if (board.ClocksHz is { Count: > 0 } clocks && !clocks.Contains(board.DefaultClockHz))
            throw new ProfileException($"Profil '{name}', sekcja board: DefaultClockHz nie należy do ClocksHz.");
        if (board.ClocksHz is not { Count: > 0 } && board.DefaultClockHz <= 0)
            throw new ProfileException($"Profil '{name}', sekcja board: DefaultClockHz musi być dodatnie.");
        foreach (var parameter in board.Parameters ?? [])
        {
            if (parameter is null || parameter.Options is not { Count: > 0 })
                throw new ProfileException($"Profil '{name}', parametr '{parameter?.Key}' musi mieć opcje.");
            if (!parameter.Options.Any(option => option.Value == parameter.Default))
                throw new ProfileException($"Profil '{name}', parametr '{parameter.Key}': Default nie należy do Options.");
            if (parameter.Group is { } group && !ParameterGroup.IsKnown(group))
                throw new ProfileException($"Profil '{name}', parametr '{parameter.Key}': nieznana grupa '{group}' (dozwolone: {string.Join(", ", ParameterGroup.All.Select(static item => item.Key))}).");
        }
        if (board.Parameters is { } all && all.Select(static parameter => parameter.Key).Distinct(StringComparer.Ordinal).Count() != all.Count)
            throw new ProfileException($"Profil '{name}', sekcja board zawiera powtórzony klucz parametru.");
        if (board.Timing is { } timing) ValidateTiming(name, timing);
    }

    private static void ValidateTiming(string name, BoardTiming timing)
    {
        var refresh = timing.DramRefreshOrOff;
        if (refresh.StealClocks < 0) throw new ProfileException($"Profil '{name}', timing.dramRefresh.stealClocks nie może być ujemne.");
        var cga = timing.CgaWaitOrOff;
        if (cga.Model is not ("off" or "average" or "slots"))
            throw new ProfileException($"Profil '{name}', timing.cgaWaitStates.model ma nieznaną wartość '{cga.Model}' (dozwolone: off, average, slots).");
        if (cga.Average < 0) throw new ProfileException($"Profil '{name}', timing.cgaWaitStates.average nie może być ujemne.");
    }
}
