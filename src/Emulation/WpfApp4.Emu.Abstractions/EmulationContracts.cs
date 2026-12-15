namespace WpfApp4.Emu.Abstractions;

public interface IBus
{
    byte Read(uint address);

    void Write(uint address, byte value);
}

public interface IWideBus : IBus
{
    ushort ReadWord(uint address) => (ushort)(Read(address) | (Read(unchecked(address + 1)) << 8));

    uint ReadDword(uint address) => Read(address)
        | ((uint)Read(unchecked(address + 1)) << 8)
        | ((uint)Read(unchecked(address + 2)) << 16)
        | ((uint)Read(unchecked(address + 3)) << 24);

    void WriteWord(uint address, ushort value)
    {
        Write(address, (byte)value);
        Write(unchecked(address + 1), (byte)(value >> 8));
    }

    void WriteDword(uint address, uint value)
    {
        Write(address, (byte)value);
        Write(unchecked(address + 1), (byte)(value >> 8));
        Write(unchecked(address + 2), (byte)(value >> 16));
        Write(unchecked(address + 3), (byte)(value >> 24));
    }
}

public interface IDirectRamBus : IWideBus
{
    byte[] DenseRam { get; }
    uint LowRamEnd { get; }
    uint HighRamStart { get; }
    bool A20Enabled { get; }
    bool TryGetCodePage(uint physicalPage, out byte[] buffer, out int pageOffset);
}

/// <summary>
/// Magistrala, która przed każdym dostępem do urządzenia (porty, pamięć wideo) woła <see cref="BeforeDeviceAccess"/>.
/// Pozwala maszynie dosynchronizować urządzenia z taktami zebranymi w partię, zanim CPU zobaczy ich stan.
/// </summary>
public interface IDeviceAccessSync
{
    Action? BeforeDeviceAccess { get; set; }
}

/// <summary>
/// Magistrala, która dokłada takty stania procesora (odświeżanie DRAM kradnie cykl, wait states pamięci wideo).
/// Machine pyta o nie po każdym kroku CPU i dolicza je do czasu, tak jak takty rozkazu.
/// </summary>
public interface ICpuStallSource
{
    /// <summary>Zwraca takty stania należne za <paramref name="cpuCycles"/> taktów pracy i zeruje oczekujące wait states.</summary>
    long TakeStallCycles(long cpuCycles);
}

/// <summary>
/// Magistrala z żądaniem przerwania czekającym w kontrolerze (PIC). Przy partiach taktów urządzeń Machine wysuwa je przed krok CPU,
/// gdy CPU może przerwanie przyjąć, bo inaczej krótkie okno STI w pętli bezczynności może minąć między partiami.
/// </summary>
public interface IPendingInterruptSource
{
    /// <summary>Czy jest niezamaskowane żądanie (tani, może być fałszywie dodatni: bez sprawdzania priorytetu i ISR).</summary>
    bool InterruptPending { get; }
}

public interface IPortBus
{
    byte In(ushort port);

    void Out(ushort port, byte value);
}

/// <summary>Port bus with native 16-bit transfers for devices such as ATA PIO data registers.</summary>
public interface IWordPortBus : IPortBus
{
    ushort InWord(ushort port) => (ushort)(In(port) | (In(unchecked((ushort)(port + 1))) << 8));

    void OutWord(ushort port, ushort value)
    {
        Out(port, (byte)value);
        Out(unchecked((ushort)(port + 1)), (byte)(value >> 8));
    }
}

public readonly record struct CpuStepResult(int Cycles, bool Halted);

public sealed record CpuSnapshot(string CpuName, int FormatVersion, byte[] State);

public interface ICpuCore
{
    string Name { get; }

    long TotalCycles { get; }

    bool Halted { get; }

    uint ProgramCounter { get; }

    void Reset();

    CpuStepResult Step();

    CpuSnapshot Capture();

    void Restore(CpuSnapshot snapshot);
}

/// <summary>Synchronizes externally controlled input levels before checking CPU halt state.</summary>
public interface ICpuInputSynchronizer
{
    /// <summary>Applies input transitions without advancing emulated time.</summary>
    void SynchronizeInputs();
}

/// <summary>CPU zatrzymał się w stanie shutdown wymagającym resetu całej maszyny.</summary>
public interface ICpuShutdownState
{
    bool Shutdown { get; }
}

/// <summary>Rdzeń udostępnia kolejne granice długiej, restartowalnej instrukcji, aby maszyna mogła pomiędzy nimi aktualizować urządzenia.</summary>
public interface ICpuInstructionSlice
{
    /// <summary>Wskazuje, że ostatni krok pozostawił rozpoczętą instrukcję do kontynuowania.</summary>
    bool IsInstructionSliceContinuation { get; }

    /// <summary>Wykonuje następną porcję rozpoczętej instrukcji albo rozpoczyna nową.</summary>
    CpuStepResult StepSlice();

    /// <summary>Wykonuje porcję lub serię porcji instrukcji w ramach budżetu <paramref name="maxCycles"/> (0 = pojedyncza porcja).</summary>
    CpuStepResult StepSlice(int maxCycles) => StepSlice();
}

/// <summary>Optional fast-path for CPUs that can execute a small cycle batch with a single dispatch and fault boundary.</summary>
public interface ICpuBatchRunner
{
    int StepBatch(int maxCycles, out bool halted);
}

public interface IInterruptible
{
    void SetIrq(bool asserted);

    void RaiseNmi();
}

/// <summary>CPU input used by a programmable interrupt controller.</summary>
public interface IPicInterruptTarget
{
    bool CanAcceptMaskableInterrupt { get; }

    void RaiseMaskableInterrupt(byte vector);
}

public interface IDevice
{
    string Name { get; }

    void Reset();

    void Advance(long cycles);
}

public interface IMemoryMapped : IDevice
{
    byte Read(uint offset);

    void Write(uint offset, byte value);
}

public interface IPortMapped : IDevice
{
    byte In(ushort port);

    void Out(ushort port, byte value);

    /// <summary>Zakresy portów, które urządzenie dekoduje; magistrala buduje z nich tablicę dekodowania.</summary>
    IReadOnlyList<PortRange> Ports => [];
}

/// <summary>Zakres portów we/wy dekodowany przez urządzenie (włącznie z końcem).</summary>
public readonly record struct PortRange(ushort Start, ushort End)
{
    public bool Contains(ushort port) => port >= Start && port <= End;

    public int Length => End - Start + 1;
}
