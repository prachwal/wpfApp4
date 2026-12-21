namespace WpfApp4.Emu.Devices.Fdc;

/// <summary>
/// Stan NEC 765. Tryb DMA wymaga zakończenia polecenia przed zapisem.
/// </summary>
public sealed record Fdc765State(
    byte Dor,
    byte Motors,
    byte Command,
    int ExpectedParameters,
    byte[] Parameters,
    byte[] Result,
    byte[][] PendingInterrupts,
    long Clock,
    int DataRateKbps,
    byte[] Cylinders,
    bool[] DiskChanged,
    bool[] EightyTrack,
    long[] LastBusyClock,
    bool[] LastBusyWrite,
    Fdc765PioState? Pio = null);

public sealed record Fdc765PioState(int Phase, byte[] Command, byte[] Result, int CommandLength, int CommandIndex,
    int ResultCount, int ResultIndex, byte[] Buffer, int BufferLength, int BufferIndex, long OverrunCycles,
    bool Motor, int[] ReadIdIndex, long[]? SeekRemaining = null, byte[]? SeekTarget = null, byte[]? SeekUnit = null,
    bool? ByteReady = null, long ByteDelay = 0);
