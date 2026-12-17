using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Ay;
using WpfApp4.Emu.Devices.Tms9918;
using WpfApp4.Emu.Devices.V9938;

namespace WpfApp4.Emu.Machines.Msx;

/// <summary>
/// Serializable full MSX1 machine snapshot (Z80 CPU, 64 KiB RAM + slot registers, TMS9918A VDP, AY-3-8910 PSG, and bus timing).
/// </summary>
public sealed record MsxSaveState(
    int Version,
    string? BiosProfileId,
    long TotalCycles,
    CpuSnapshot Cpu,
    MsxMemoryStateSnapshot Memory,
    Tms9918aStateSnapshot Vdp,
    Ay38910StateSnapshot Ay,
    MsxBusStateSnapshot Bus,
    V9938State? Vdp2 = null)
{
    public const int CurrentVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        PropertyNameCaseInsensitive = true
    };

    public byte[] Serialize() => JsonSerializer.SerializeToUtf8Bytes(this, JsonOptions);

    public static MsxSaveState Deserialize(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        MsxSaveState state = JsonSerializer.Deserialize<MsxSaveState>(data, JsonOptions)
            ?? throw new InvalidDataException("Invalid MSX save state file.");
        if (state.Version != CurrentVersion)
        {
            throw new InvalidDataException($"Unsupported MSX save state version {state.Version} (expected {CurrentVersion}).");
        }

        if (state.Cpu is null || state.Memory is null || state.Vdp is null || state.Ay is null || state.Bus is null)
        {
            throw new InvalidDataException("MSX save state is missing required hardware snapshots.");
        }

        return state;
    }
}
