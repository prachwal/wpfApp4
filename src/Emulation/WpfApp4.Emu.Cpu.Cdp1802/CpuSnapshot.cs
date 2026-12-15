namespace WpfApp4.Emu.Cpu.Cdp1802;

/// <summary>Immutable CPU state captured after a committed machine cycle.</summary>
public sealed class CpuSnapshot
{
    internal CpuSnapshot(
        string model,
        string profile,
        string registrySignature,
        string memorySignature,
        ReadOnlySpan<ushort> registers,
        ReadOnlySpan<byte> internalRam,
        string internalRomFingerprint,
        byte d,
        bool df,
        byte p,
        byte x,
        bool ie,
        bool i,
        bool n,
        bool q,
        byte t,
        MachineCycle cycle,
        MachineCycle nextCycle,
        CpuMode mode,
        byte stage,
        byte tempHigh,
        byte tempLow,
        bool extendedPrefixPending,
        byte counter,
        byte counterHolding,
        byte counterPrescaler,
        CounterTimerMode counterMode,
        bool counterInterrupt,
        bool counterInterruptEnable,
        bool externalInterruptEnable,
        bool toggleQ,
        DmaDirection dma,
        byte opcode,
        byte extendedOpcode,
        byte? trapOpcode,
        ushort trapAddress,
        long totalClocks,
        bool isIdle)
    {
        Model = model;
        Profile = profile;
        RegistrySignature = registrySignature;
        MemorySignature = memorySignature ?? throw new ArgumentNullException(nameof(memorySignature));
        Registers = registers.ToArray();
        InternalRam = internalRam.ToArray();
        InternalRomFingerprint = internalRomFingerprint ?? throw new ArgumentNullException(nameof(internalRomFingerprint));
        D = d;
        DF = df;
        P = p;
        X = x;
        IE = ie;
        I = i;
        N = n;
        Q = q;
        T = t;
        Cycle = cycle;
        NextCycle = nextCycle;
        Mode = mode;
        Stage = stage;
        TempHigh = tempHigh;
        TempLow = tempLow;
        ExtendedPrefixPending = extendedPrefixPending;
        Counter = counter;
        CounterHolding = counterHolding;
        CounterPrescaler = counterPrescaler;
        CounterMode = counterMode;
        CounterInterrupt = counterInterrupt;
        CounterInterruptEnable = counterInterruptEnable;
        ExternalInterruptEnable = externalInterruptEnable;
        ToggleQ = toggleQ;
        Dma = dma;
        Opcode = opcode;
        ExtendedOpcode = extendedOpcode;
        TrapOpcode = trapOpcode;
        TrapAddress = trapAddress;
        TotalClocks = totalClocks;
        IsIdle = isIdle;
    }

    /// <summary>Gets the exact processor model identifier.</summary>
    public string Model { get; }

    /// <summary>Gets the timing profile name.</summary>
    public string Profile { get; }

    /// <summary>Gets the opcode registry signature.</summary>
    public string RegistrySignature { get; }

    /// <summary>Gets the internal memory layout signature.</summary>
    public string MemorySignature { get; }

    /// <summary>Gets the register file copy.</summary>
    public ReadOnlyMemory<ushort> Registers { get; }

    /// <summary>Gets the internal RAM copy; empty for models without internal RAM.</summary>
    public ReadOnlyMemory<byte> InternalRam { get; }

    /// <summary>Gets the lowercase SHA-256 fingerprint of the internal ROM, or an empty string.</summary>
    public string InternalRomFingerprint { get; }

    /// <summary>Gets the data register.</summary>
    public byte D { get; }

    /// <summary>Gets a value indicating whether the data flag is set.</summary>
    public bool DF { get; }

    /// <summary>Gets the program-counter selector.</summary>
    public byte P { get; }

    /// <summary>Gets the data-pointer selector.</summary>
    public byte X { get; }

    /// <summary>Gets a value indicating whether interrupts are enabled.</summary>
    public bool IE { get; }

    /// <summary>Gets a value indicating whether an interrupt is in progress.</summary>
    public bool I { get; }

    /// <summary>Gets a value indicating whether a nested interrupt is latched.</summary>
    public bool N { get; }

    /// <summary>Gets a value indicating whether the output latch Q is set.</summary>
    public bool Q { get; }

    /// <summary>Gets the temporary register T.</summary>
    public byte T { get; }

    /// <summary>Gets the current machine cycle.</summary>
    public MachineCycle Cycle { get; }

    /// <summary>Gets the machine cycle that follows the current one.</summary>
    public MachineCycle NextCycle { get; }

    /// <summary>Gets the hardware mode latched at the last step.</summary>
    public CpuMode Mode { get; }

    /// <summary>Gets the zero-based execution stage inside S1.</summary>
    public byte Stage { get; }

    /// <summary>Gets the temporary high address byte of a multi-cycle instruction.</summary>
    public byte TempHigh { get; }

    /// <summary>Gets the temporary low byte of a multi-stage extended instruction.</summary>
    public byte TempLow { get; }

    /// <summary>Gets a value indicating whether an extension opcode fetch is pending.</summary>
    public bool ExtendedPrefixPending { get; }

    /// <summary>Gets the counter value.</summary>
    public byte Counter { get; }

    /// <summary>Gets the counter holding register.</summary>
    public byte CounterHolding { get; }

    /// <summary>Gets the divide-by-32 prescaler value.</summary>
    public byte CounterPrescaler { get; }

    /// <summary>Gets the counter/timer mode.</summary>
    public CounterTimerMode CounterMode { get; }

    /// <summary>Gets a value indicating whether a counter interrupt is latched.</summary>
    public bool CounterInterrupt { get; }

    /// <summary>Gets a value indicating whether the counter interrupt is enabled.</summary>
    public bool CounterInterruptEnable { get; }

    /// <summary>Gets a value indicating whether the external interrupt is enabled.</summary>
    public bool ExternalInterruptEnable { get; }

    /// <summary>Gets a value indicating whether counter underflow toggles Q.</summary>
    public bool ToggleQ { get; }

    /// <summary>Gets the accepted DMA direction.</summary>
    public DmaDirection Dma { get; }

    /// <summary>Gets the fetched opcode.</summary>
    public byte Opcode { get; }

    /// <summary>Gets the fetched extension opcode.</summary>
    public byte ExtendedOpcode { get; }

    /// <summary>Gets the pending trap opcode, if any.</summary>
    public byte? TrapOpcode { get; }

    /// <summary>Gets the address of the trapped instruction.</summary>
    public ushort TrapAddress { get; }

    /// <summary>Gets accumulated processor clocks.</summary>
    public long TotalClocks { get; }

    /// <summary>Gets a value indicating whether instruction fetch is halted.</summary>
    public bool IsIdle { get; }

    internal static CpuSnapshot Capture(CpuState state, string model, string profile, string registrySignature, string memorySignature, ReadOnlySpan<byte> internalRam, string romFingerprint)
    {
        return new CpuSnapshot(
            model,
            profile,
            registrySignature,
            memorySignature,
            state.Registers,
            internalRam,
            romFingerprint,
            state.D,
            state.DF,
            state.P,
            state.X,
            state.IE,
            state.I,
            state.N,
            state.Q,
            state.T,
            state.Cycle,
            state.NextCycle,
            state.Mode,
            state.Stage,
            state.TempHigh,
            state.TempLow,
            state.ExtendedPrefixPending,
            state.Counter,
            state.CounterHolding,
            state.CounterPrescaler,
            state.CounterMode,
            state.CounterInterrupt,
            state.CounterInterruptEnable,
            state.ExternalInterruptEnable,
            state.ToggleQ,
            state.Dma,
            state.Opcode,
            state.ExtendedOpcode,
            state.Trap?.Opcode,
            state.Trap?.Address ?? 0,
            state.TotalClocks,
            state.IsIdle);
    }

    internal static void ValidateAgainst(CpuSnapshot snapshot, string model, string profile, string registrySignature, CpuVariant variant, int ramLength, string romFingerprint)
    {
        if (!string.Equals(snapshot.Model, model, StringComparison.Ordinal))
        {
            throw new ArgumentException($"Snapshot model '{snapshot.Model}' does not match '{model}'.", nameof(snapshot));
        }

        if (!string.Equals(snapshot.Profile, profile, StringComparison.Ordinal))
        {
            throw new ArgumentException($"Snapshot profile '{snapshot.Profile}' does not match '{profile}'.", nameof(snapshot));
        }

        if (!string.Equals(snapshot.RegistrySignature, registrySignature, StringComparison.Ordinal))
        {
            throw new ArgumentException("Snapshot registry signature is not compatible.", nameof(snapshot));
        }

        if (!string.Equals(snapshot.MemorySignature, variant.LayoutSignature, StringComparison.Ordinal))
        {
            throw new ArgumentException("Snapshot memory layout is not compatible.", nameof(snapshot));
        }

        if (snapshot.P > 0x0F || snapshot.X > 0x0F)
        {
            throw new ArgumentException("Snapshot P and X must be between 0 and 15.", nameof(snapshot));
        }

        if (!Enum.IsDefined(snapshot.Dma))
        {
            throw new ArgumentException("Snapshot DMA direction must be a defined value.", nameof(snapshot));
        }

        if (snapshot.InternalRam.Length != ramLength)
        {
            throw new ArgumentException("Snapshot internal RAM size is not compatible.", nameof(snapshot));
        }

        if (!string.Equals(
            snapshot.InternalRomFingerprint,
            romFingerprint,
            StringComparison.Ordinal))
        {
            throw new ArgumentException("Snapshot internal ROM fingerprint is not compatible.", nameof(snapshot));
        }

        if (!Enum.IsDefined(snapshot.Mode) || !variant.IsModeValid(snapshot.Mode))
        {
            throw new ArgumentException("Snapshot mode is not valid for this variant.", nameof(snapshot));
        }

        if (snapshot.CounterPrescaler > 31)
        {
            throw new ArgumentException("Snapshot counter prescaler must not exceed 31.", nameof(snapshot));
        }

        if (!Enum.IsDefined(snapshot.CounterMode))
        {
            throw new ArgumentException("Snapshot counter mode must be a defined value.", nameof(snapshot));
        }

        if (!Enum.IsDefined(snapshot.Cycle) || !Enum.IsDefined(snapshot.NextCycle)
            || snapshot.Cycle == MachineCycle.None || snapshot.NextCycle == MachineCycle.None)
        {
            throw new ArgumentException("Snapshot machine cycles must be defined values.", nameof(snapshot));
        }

        if (snapshot.Registers.Length != CpuState.RegisterCount)
        {
            throw new ArgumentException("Snapshot register file has an unexpected size.", nameof(snapshot));
        }
    }

    internal void ApplyTo(CpuState state)
    {
        Registers.Span.CopyTo(state.Registers);
        state.D = D;
        state.DF = DF;
        state.P = P;
        state.X = X;
        state.IE = IE;
        state.I = I;
        state.N = N;
        state.Q = Q;
        state.T = T;
        state.Cycle = Cycle;
        state.NextCycle = NextCycle;
        state.Mode = Mode;
        state.Stage = Stage;
        state.TempHigh = TempHigh;
        state.TempLow = TempLow;
        state.ExtendedPrefixPending = ExtendedPrefixPending;
        state.Counter = Counter;
        state.CounterHolding = CounterHolding;
        state.CounterPrescaler = CounterPrescaler;
        state.CounterMode = CounterMode;
        state.CounterInterrupt = CounterInterrupt;
        state.CounterInterruptEnable = CounterInterruptEnable;
        state.ExternalInterruptEnable = ExternalInterruptEnable;
        state.ToggleQ = ToggleQ;
        state.Dma = Dma;
        state.Opcode = Opcode;
        state.ExtendedOpcode = ExtendedOpcode;
        state.Trap = TrapOpcode is byte opcode
            ? new TrapInfo(Model, TrapAddress, opcode)
            : null;
        state.TotalClocks = TotalClocks;
        state.IsIdle = IsIdle;
    }
}
