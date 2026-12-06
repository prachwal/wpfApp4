using System.Text.Json;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Cpu.I80386;

public sealed partial class Cpu80386
{
    private static readonly JsonSerializerOptions SnapshotOptions = new() { PropertyNameCaseInsensitive = false };

    public CpuSnapshot Capture()
    {
        var state = new CpuSnapshotState(State, TotalCycles, InterruptVector, _interruptShadow, IsInstructionSliceContinuation, _repeatContinuation, Model, State.RawEflags, _pendingNativeFpuError);
        return new CpuSnapshot(Name, 1, JsonSerializer.SerializeToUtf8Bytes(state, SnapshotOptions));
    }

    public void Restore(CpuSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.CpuName != Name || snapshot.FormatVersion != 1)
            throw new ArgumentException("Migawka nie pasuje do rdzenia Intel 80386.", nameof(snapshot));
        var restored = JsonSerializer.Deserialize<CpuSnapshotState>(snapshot.State, SnapshotOptions)
            ?? throw new ArgumentException("Nieprawidłowa migawka Intel 80386.", nameof(snapshot));
        if (restored.Model != Model)
            throw new ArgumentException("Migawka ma inny model procesora.", nameof(snapshot));
        State = restored.State ?? throw new ArgumentException("Migawka nie zawiera stanu Intel 80386.", nameof(snapshot));
        _pendingNativeFpuError = restored.PendingNativeFpuError;
        State.EflagsMask = Cpu80386State.GetEflagsMask(Model);
        if (restored.RawEflags is uint rawEflags) State.RawEflags = rawEflags;
        FlushTlb();
        TotalCycles = restored.TotalCycles;
        InterruptVector = restored.InterruptVector;
        _interruptShadow = restored.InterruptShadow;
        _setsInterruptShadow = false;
        IsInstructionSliceContinuation = restored.InstructionSliceContinuation;
        _repeatContinuation = restored.RepeatContinuation;
    }

    private sealed record CpuSnapshotState(
        Cpu80386State State,
        long TotalCycles,
        byte InterruptVector,
        bool InterruptShadow,
        bool InstructionSliceContinuation,
        Cpu80386RepeatContinuation? RepeatContinuation = null,
        Cpu80386Model Model = Cpu80386Model.I80386DX,
        uint? RawEflags = null,
        bool PendingNativeFpuError = false);
}
