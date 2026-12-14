using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc;

/// <summary>
/// Pełna migawka IBM PC/XT do zapisu stanu (F5/F9): rdzeń 8088 (<see cref="CpuSnapshot"/>), cała magistrala z RAM,
/// układami i kartą wideo (<see cref="PcBusState"/>), profil i licznik taktów. Zapis jako JSON UTF-8, jak w pozostałych maszynach.
/// </summary>
public sealed record PcSaveState(int Version, string ProfileId, long TotalCycles, CpuSnapshot Cpu, PcBusState Bus)
{
    public const int CurrentVersion = 1;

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

        if (state.Version != CurrentVersion)
            throw new InvalidDataException($"Nieobsługiwana wersja stanu IBM PC {state.Version} (oczekiwano {CurrentVersion}).");
        if (string.IsNullOrWhiteSpace(state.ProfileId) || state.Cpu is null || state.Bus is null)
            throw new InvalidDataException("Plik stanu IBM PC jest niekompletny.");
        return state;
    }

    /// <summary>Zapisuje stan składanej maszyny. Wymaga, żeby magistrala była w stanie bezczynnym (FDC bez polecenia).</summary>
    public static PcSaveState Capture(string profileId, long totalCycles, BuiltMachine built)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(profileId);
        ArgumentNullException.ThrowIfNull(built);
        var bus = (PcBus)built.Devices["bus"];
        return new PcSaveState(CurrentVersion, profileId, totalCycles, built.Machine.Cpu.Capture(), bus.CaptureState());
    }

    /// <summary>Wczytuje stan do składanej maszyny tej samej konfiguracji (sprawdza <see cref="PcBus.RestoreState"/>).</summary>
    public void RestoreTo(BuiltMachine built)
    {
        ArgumentNullException.ThrowIfNull(built);
        var bus = (PcBus)built.Devices["bus"];
        bus.RestoreState(Bus);
        built.Machine.Cpu.Restore(Cpu);
    }
}
