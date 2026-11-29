namespace WpfApp4.Emu.Abstractions.Serial;

public enum SerialParity { None, Even, Odd, Mark, Space }

/// <summary>How one end of the line frames its bytes.</summary>
public sealed record SerialLineSettings(int Baud, int DataBits = 8, SerialParity Parity = SerialParity.None, int StopBits = 1)
{
    private const string ParityLetters = "NEOMS";

    public static SerialLineSettings Default { get; } = new(2400);

    /// <summary>The usual short form, for example 8N1 or 7E1.</summary>
    public string Format => $"{DataBits}{ParityLetters[(int)Parity]}{StopBits}";

    public static bool TryParse(int baud, string? format, out SerialLineSettings settings)
    {
        settings = Default;
        if (baud is < 50 or > 230_400 || format is not { Length: 3 }) return false;
        var data = format[0] - '0';
        var parity = ParityLetters.IndexOf(char.ToUpperInvariant(format[1]), StringComparison.Ordinal);
        var stop = format[2] - '0';
        if (data is < 5 or > 8 || parity < 0 || stop is < 1 or > 2) return false;
        settings = new SerialLineSettings(baud, data, (SerialParity)parity, stop);
        return true;
    }
}

/// <summary>Lines the computer drives. True means asserted.</summary>
public readonly record struct SerialControlLines(bool Dtr, bool Rts);

/// <summary>Lines the far device drives. True means asserted.</summary>
public readonly record struct SerialDeviceLines(bool Cts, bool Dsr, bool Dcd, bool Ri);

/// <summary>A received character and what was wrong with its frame.</summary>
public readonly record struct SerialByte(byte Value, bool FramingError, bool ParityError);

/// <summary>
/// A machine's end of the cable: a user-port adapter or a serial chip. The cable tells it how the far end is set up.
/// All members are used on the emulation thread.
/// </summary>
public interface ISerialMachinePort
{
    SerialLineSettings FarSettings { get; set; }

    /// <summary>The far end starts no new frame while the computer's RTS is inactive.</summary>
    bool HonorRts { get; set; }

    /// <summary>A plug that wires TXD back to RXD: bits return exactly as the computer sent them.</summary>
    bool WirePlug { get; set; }

    SerialControlLines ComputerLines { get; }

    /// <summary>A character from the computer, as the far end reads it.</summary>
    event Action<SerialByte>? FarReceived;

    /// <summary>Queues a character from the far end; false when the queue is full.</summary>
    bool TrySendToComputer(byte value);

    /// <summary>Drops characters that are queued and not yet on the wire.</summary>
    void DiscardPending();

    /// <summary>Null when nothing is plugged in; the adapter then shows what its hardware shows with open pins.</summary>
    void SetDeviceLines(SerialDeviceLines? lines);
}
