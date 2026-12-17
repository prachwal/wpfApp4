using System.IO;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Cia;
using WpfApp4.Emu.Devices;
using WpfApp4.Emu.Devices.Sid;
using WpfApp4.Emu.Machines.C64.Cartridges;
using WpfApp4.Emu.Machines.C64.Cycle;

namespace WpfApp4.Modules.Emulator.Services;

/// <summary>
/// Serializable full Commodore 64 machine snapshot (CPU + 64 KB RAM/ColorRAM/PLA + SID + Region + optional 2nd SID/REU).
/// </summary>
public sealed record C64SaveState(
    int Version,
    TvStandard Region,
    SidModel SidModel,
    long TotalCycles,
    CpuSnapshot Cpu,
    C64CycleBusState Bus,
    Mos6581SidState? Sid,
    Cia6526Revision CiaRevision = Cia6526Revision.Mos6526,
    ushort? SecondSidAddress = null,
    Mos6581SidState? SecondSid = null,
    ReuCartridgeState? Reu = null)
{
    public const int CurrentVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        PropertyNameCaseInsensitive = true
    };

    public byte[] Serialize() => JsonSerializer.SerializeToUtf8Bytes(this, JsonOptions);

    public static C64SaveState Deserialize(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        C64SaveState state = JsonSerializer.Deserialize<C64SaveState>(data, JsonOptions)
            ?? throw new InvalidDataException("Invalid C64 save state file.");
        if (state.Version != CurrentVersion)
        {
            throw new InvalidDataException($"Unsupported save state version {state.Version} (expected {CurrentVersion}).");
        }

        return state;
    }
}
