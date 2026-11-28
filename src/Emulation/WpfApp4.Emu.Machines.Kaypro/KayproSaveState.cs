using System.IO;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Devices.Z80Pio;
using WpfApp4.Emu.Devices.Z80Sio;

namespace WpfApp4.Emu.Machines.Kaypro;

/// <summary>
/// JSON UTF-8 serializable snapshot of the Kaypro II / 4 machine state:
/// active profile, total CPU cycles, Z80 CPU snapshot, 64 KB RAM, video RAM, ROM bank flag, PIO, and SIO registers.
/// </summary>
public sealed record KayproSaveState(
    int Version,
    string ProfileId,
    long TotalCycles,
    CpuSnapshot CpuSnapshot,
    byte[] Ram,
    byte[] VideoRam,
    bool RomEnabled,
    byte SystemPort,
    bool LastNmi,
    Z80PioStateSnapshot PioGeneral,
    Z80PioStateSnapshot PioSystem,
    Z80SioStateSnapshot Sio)
{
    public const int CurrentVersion = 1;
    public const int ExpectedRamSize = 65_536;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        PropertyNameCaseInsensitive = true
    };

    public byte[] Serialize() => JsonSerializer.SerializeToUtf8Bytes(this, JsonOptions);

    public static KayproSaveState Deserialize(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        KayproSaveState state = JsonSerializer.Deserialize<KayproSaveState>(data, JsonOptions)
            ?? throw new InvalidDataException("Invalid Kaypro save state file.");
        if (state.Version != CurrentVersion)
        {
            throw new InvalidDataException($"Unsupported Kaypro save state version {state.Version} (expected {CurrentVersion}).");
        }

        if (string.IsNullOrWhiteSpace(state.ProfileId)
            || state.CpuSnapshot is null
            || state.Ram is null
            || state.Ram.Length != ExpectedRamSize
            || state.VideoRam is null
            || state.VideoRam.Length < 2048
            || state.PioGeneral is null
            || state.PioSystem is null
            || state.Sio is null)
        {
            throw new InvalidDataException("Kaypro save state is missing required hardware snapshots.");
        }

        return state;
    }

    public static KayproSaveState Capture(KayproBus bus, CpuZ80 cpu, string profileId, long totalCycles)
    {
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(cpu);
        ArgumentException.ThrowIfNullOrWhiteSpace(profileId);

        return new KayproSaveState(
            Version: CurrentVersion,
            ProfileId: profileId,
            TotalCycles: totalCycles,
            CpuSnapshot: cpu.Capture(),
            Ram: bus.CaptureRam(),
            VideoRam: bus.Video.CaptureMemory(),
            RomEnabled: bus.RomBankSelected,
            SystemPort: bus.SystemPortValue,
            LastNmi: bus.LastNmi,
            PioGeneral: bus.PioGeneral.CaptureState(),
            PioSystem: bus.PioSystem.CaptureState(),
            Sio: bus.Sio.CaptureState());
    }

    public void Restore(KayproBus bus, CpuZ80 cpu)
    {
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(cpu);

        byte systemPort = RomEnabled
            ? (byte)(SystemPort | KayproBus.RomBankBit)
            : (byte)(SystemPort & ~KayproBus.RomBankBit);

        bus.RestoreState(Ram, systemPort, LastNmi);
        bus.Video.RestoreMemory(VideoRam);
        bus.PioGeneral.RestoreState(PioGeneral);
        bus.PioSystem.RestoreState(PioSystem);
        bus.Sio.RestoreState(Sio);
        cpu.Restore(CpuSnapshot);
    }
}
