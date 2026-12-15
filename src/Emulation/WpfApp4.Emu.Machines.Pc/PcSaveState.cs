using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc;

/// <summary>
/// Migawka IBM PC: rdzeń CPU, stan XT w <see cref="PcBusState"/> (format v1) albo stałego AT 5170 w <see cref="AtBusSaveState"/> (format v2), profil i liczbę taktów.
/// Zapis jako JSON UTF-8, jak w pozostałych maszynach.
/// </summary>
public sealed record PcSaveState(int Version, string ProfileId, long TotalCycles, CpuSnapshot Cpu,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PcBusState? Bus,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AtBusSaveState? AtBus = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MachineConfiguration? Configuration { get; init; }

    /// <summary>Version 1 is the existing XT format.</summary>
    public const int CurrentVersion = 1;
    public const int AtVersion = 2;
    public const int Pc386Version = 3;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    public byte[] Serialize() => JsonSerializer.SerializeToUtf8Bytes(this, JsonOptions);

    /// <exception cref="InvalidDataException">Plik nie jest migawką IBM PC tej wersji albo jest niekompletny.</exception>
    public static PcSaveState Deserialize(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        PcSaveState state;
        try
        {
            state = JsonSerializer.Deserialize<PcSaveState>(data, JsonOptions)
                ?? throw new InvalidDataException("Nieprawidłowy plik stanu IBM PC.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Nieprawidłowy plik stanu IBM PC.", ex);
        }

        if (state.Version is not (CurrentVersion or AtVersion or Pc386Version))
            throw new InvalidDataException($"Nieobsługiwana wersja stanu IBM PC {state.Version}.");
        if (string.IsNullOrWhiteSpace(state.ProfileId) || state.Cpu is null
            || (state.Configuration is { } configuration && (configuration.Id != state.ProfileId
                || string.IsNullOrWhiteSpace(configuration.BoardKey) || configuration.Components is null
                || configuration.Components.Any(component => component is null || string.IsNullOrWhiteSpace(component.ComponentId))))
            || (state.Version == CurrentVersion && (state.Bus is null || state.AtBus is not null))
            || (state.Version == AtVersion && (state.Bus is not null || state.AtBus is null || state.AtBus.CpuModel is not null || state.AtBus.Fpu387 is not null || state.AtBus.Cd is not null || state.AtBus.ExtendedRamPages is not null))
            || (state.Version == Pc386Version && (state.Bus is not null || state.AtBus?.CpuModel is null || state.AtBus.Fpu is not null)))
            throw new InvalidDataException("Plik stanu IBM PC jest niekompletny.");
        return state;
    }

    /// <summary>Zapisuje stan składanej maszyny. Wymaga, żeby magistrala była w stanie bezczynnym (FDC bez polecenia).</summary>
    public static PcSaveState Capture(string profileId, long totalCycles, BuiltMachine built)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(profileId);
        ArgumentNullException.ThrowIfNull(built);
        if (built.Devices["bus"] is AtBus atBus)
            return new PcSaveState(atBus.Is386Snapshot ? Pc386Version : AtVersion, profileId, totalCycles, built.Machine.Cpu.Capture(), null, atBus.CaptureState());
        var bus = (PcBus)built.Devices["bus"];
        return new PcSaveState(CurrentVersion, profileId, totalCycles, built.Machine.Cpu.Capture(), bus.CaptureState());
    }

    /// <summary>Wczytuje stan do składanej maszyny tej samej konfiguracji (sprawdza <see cref="PcBus.RestoreState"/>).</summary>
    public void RestoreTo(BuiltMachine built)
    {
        ArgumentNullException.ThrowIfNull(built);
        if (Version is AtVersion or Pc386Version)
        {
            if (Bus is not null || AtBus is null || built.Devices["bus"] is not AtBus atBus
                || (Version == Pc386Version) != atBus.Is386Snapshot
                || (Version == AtVersion && (AtBus.CpuModel is not null || AtBus.Fpu387 is not null || AtBus.Cd is not null || AtBus.ExtendedRamPages is not null))
                || (Version == Pc386Version && (AtBus.CpuModel is null || AtBus.Fpu is not null)))
                throw new InvalidDataException("Stan AT nie pasuje do złożonej maszyny.");
            atBus.RestoreState(AtBus);
        }
        else
        {
            if (Version != CurrentVersion || Bus is null || AtBus is not null || built.Devices["bus"] is not PcBus bus)
                throw new InvalidDataException("Stan XT nie pasuje do złożonej maszyny.");
            bus.RestoreState(Bus);
        }
        built.Machine.Cpu.Restore(Cpu);
    }
}
