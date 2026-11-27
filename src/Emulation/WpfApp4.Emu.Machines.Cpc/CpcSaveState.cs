using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Ay;
using WpfApp4.Emu.Devices.Crtc;

namespace WpfApp4.Emu.Machines.Cpc;

/// <summary>
/// Serializable full Amstrad CPC 464/6128 machine snapshot
/// (CPU + RAM/ROM banking + Gate Array + CRTC 6545 + PPI 8255 + AY-3-8910 + Bus).
/// </summary>
public sealed record CpcSaveState(
    int Version,
    string ModelId,
    long TotalCycles,
    CpuSnapshot Cpu,
    CpcMemoryState Memory,
    CpcGateArray.GateArrayState GateArray,
    Crtc6545State Crtc,
    CpcPpiState Ppi,
    Ay38910StateSnapshot Ay,
    CpcBusState Bus)
{
    public const int CurrentVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        PropertyNameCaseInsensitive = true
    };

    public byte[] Serialize() => JsonSerializer.SerializeToUtf8Bytes(this, JsonOptions);

    public static CpcSaveState Deserialize(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        CpcSaveState state = JsonSerializer.Deserialize<CpcSaveState>(data, JsonOptions)
            ?? throw new InvalidDataException("Invalid Amstrad CPC save state file.");
        if (state.Version != CurrentVersion)
        {
            throw new InvalidDataException($"Unsupported CPC save state version {state.Version} (expected {CurrentVersion}).");
        }

        if (string.IsNullOrWhiteSpace(state.ModelId) || CpcModel.For(state.ModelId) is null)
        {
            throw new InvalidDataException($"Unsupported CPC model '{state.ModelId}'.");
        }

        if (state.Cpu is null || state.Memory is null || state.GateArray is null || state.Crtc is null || state.Ppi is null || state.Ay is null || state.Bus is null)
        {
            throw new InvalidDataException("Incomplete Amstrad CPC save state file.");
        }

        return state;
    }

    public static CpcSaveState Capture(CpcModel model, ICpuCore cpu, CpcBus bus, long totalCycles)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(cpu);
        ArgumentNullException.ThrowIfNull(bus);

        return new CpcSaveState(
            CurrentVersion,
            model.Key,
            totalCycles,
            cpu.Capture(),
            bus.Memory.CaptureState(),
            bus.GateArray.CaptureState(),
            bus.Crtc.CaptureState(),
            bus.Ppi.CaptureState(),
            bus.Ay.CaptureState(),
            bus.CaptureState());
    }

    public void RestoreTo(ICpuCore cpu, CpcBus bus)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        ArgumentNullException.ThrowIfNull(bus);

        bus.Memory.RestoreState(Memory);
        bus.GateArray.RestoreState(GateArray);
        bus.Crtc.RestoreState(Crtc);
        bus.Ay.RestoreState(Ay);
        bus.Ppi.RestoreState(Ppi);
        cpu.Restore(Cpu);
        bus.RestoreState(Bus);
    }
}
