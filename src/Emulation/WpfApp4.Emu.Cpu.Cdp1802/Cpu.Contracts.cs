using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using SharedSnapshot = WpfApp4.Emu.Abstractions.CpuSnapshot;

namespace WpfApp4.Emu.Cpu.Cdp1802;

public sealed partial class Cpu : IDebuggableCpu, ICpuInstructionSlice, ICpuInputSynchronizer
{
    private const int SnapshotVersion = 1;

    /// <inheritdoc />
    public string Name => Model;

    /// <inheritdoc />
    public long TotalCycles => state.TotalClocks;

    /// <inheritdoc />
    public bool Halted => state.Trap is not null || Mode is CpuMode.Pause or CpuMode.Reset;

    /// <inheritdoc />
    public void SynchronizeInputs()
    {
        var mode = Mode;
        if (mode is CpuMode.Pause or CpuMode.Reset && state.Mode != mode)
        {
            Step();
        }
    }

    /// <inheritdoc />
    public uint ProgramCounter => state.Registers[state.P];

    /// <inheritdoc />
    public bool IsInstructionSliceContinuation => !state.IsIdle && (state.Cycle == MachineCycle.S1 || state.ExtendedPrefixPending);

    /// <inheritdoc />
    public IReadOnlyList<RegisterValue> Registers
    {
        get
        {
            var registers = new RegisterValue[23];
            for (var index = 0; index < 16; index++)
            {
                registers[index] = new RegisterValue($"R{index}", state.Registers[index], 16);
            }

            registers[16] = new RegisterValue("D", state.D, 8);
            registers[17] = new RegisterValue("P", state.P, 4);
            registers[18] = new RegisterValue("X", state.X, 4);
            registers[19] = new RegisterValue("T", state.T, 8);
            registers[20] = new RegisterValue("DF", state.DF ? 1 : 0, 1);
            registers[21] = new RegisterValue("IE", state.IE ? 1 : 0, 1);
            registers[22] = new RegisterValue("Q", state.Q ? 1 : 0, 1);
            return registers;
        }
    }

    /// <inheritdoc />
    public long GetRegister(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        foreach (var register in Registers)
        {
            if (string.Equals(register.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return register.Value;
            }
        }

        throw new ArgumentException("Unknown register.", nameof(name));
    }

    /// <inheritdoc />
    public void SetRegister(string name, long value)
    {
        ArgumentNullException.ThrowIfNull(name);
        var upper = name.ToUpperInvariant();
        if (upper.Length > 1 && upper[0] == 'R' && int.TryParse(upper.AsSpan(1), out var index) && index is >= 0 and < 16)
        {
            state.Registers[index] = unchecked((ushort)value);
            return;
        }

        switch (upper)
        {
            case "D": state.D = unchecked((byte)value); break;
            case "P": state.P = (byte)(value & 15); break;
            case "X": state.X = (byte)(value & 15); break;
            case "T": state.T = unchecked((byte)value); break;
            case "DF": state.DF = value != 0; break;
            case "IE": state.IE = value != 0; break;
            case "Q": Host.Io.SetQ(ref state, value != 0); break;
            default: throw new ArgumentException("Unknown register.", nameof(name));
        }
    }

    CpuStepResult ICpuCore.Step()
    {
        var result = StepSlice();
        var clocks = result.Cycles;
        while (!result.Halted && result.Cycles > 0 && IsInstructionSliceContinuation)
        {
            result = StepSlice();
            clocks += result.Cycles;
        }

        return new CpuStepResult(clocks, result.Halted);
    }

    /// <inheritdoc />
    public CpuStepResult StepSlice()
    {
        var result = Step();
        if (result.Clocks == 0 && result.Status is StepStatus.Paused or StepStatus.Reset)
        {
            var clocks = Profile.Timing.NormalCycleClocks;
            state.TotalClocks = checked(state.TotalClocks + clocks);
            return new CpuStepResult(clocks, true);
        }

        return new CpuStepResult(result.Clocks, result.Status != StepStatus.Executed || Halted);
    }

    SharedSnapshot ICpuCore.Capture()
    {
        var snapshot = Snapshot();
        var payload = new SnapshotPayload(CpuStateCopier.Clone(state), snapshot.Registers.ToArray(), snapshot.Profile,
            snapshot.RegistrySignature, snapshot.MemorySignature, snapshot.InternalRam.ToArray(), snapshot.InternalRomFingerprint);
        return new SharedSnapshot(Model, SnapshotVersion, JsonSerializer.SerializeToUtf8Bytes(payload));
    }

    void ICpuCore.Restore(SharedSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.FormatVersion != SnapshotVersion || !string.Equals(snapshot.CpuName, Model, StringComparison.Ordinal))
        {
            throw new ArgumentException("Snapshot model or version is not compatible.", nameof(snapshot));
        }

        var payload = JsonSerializer.Deserialize<SnapshotPayload>(snapshot.State)
            ?? throw new ArgumentException("Snapshot state is invalid.", nameof(snapshot));
        if (payload.Registers.Length != CpuState.RegisterCount)
        {
            throw new ArgumentException("Snapshot register count is invalid.", nameof(snapshot));
        }

        payload.Registers.CopyTo(payload.State.Registers, 0);
        var cpuSnapshot = CpuSnapshot.Capture(payload.State, snapshot.CpuName, payload.Profile, payload.RegistrySignature,
            payload.MemorySignature, payload.InternalRam, payload.InternalRomFingerprint);
        Restore(cpuSnapshot);
    }

    private sealed record SnapshotPayload(CpuState State, ushort[] Registers, string Profile, string RegistrySignature,
        string MemorySignature, byte[] InternalRam, string InternalRomFingerprint);
}
