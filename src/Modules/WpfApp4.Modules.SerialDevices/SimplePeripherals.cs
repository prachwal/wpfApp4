using WpfApp4.Services;

namespace WpfApp4.Modules.SerialDevices;

/// <summary>A plug with TXD wired to RXD: whatever the computer sends comes straight back.</summary>
public sealed class LoopbackPeripheral : ISerialPeripheral
{
    public const int Capacity = 64 * 1024;
    private readonly Queue<byte> _bytes = new();

    public string Status => "TXD → RXD";

    public void Receive(byte value)
    {
        if (_bytes.Count < Capacity) _bytes.Enqueue(value);
    }

    public bool TryRead(out byte value) => _bytes.TryDequeue(out value);

    public void Dispose() => _bytes.Clear();
}

/// <summary>A terminal worked by hand: the transcript shows the computer's output and typed text goes back to it.</summary>
public sealed class TerminalPeripheral : ISerialPeripheral, ISerialTextInput
{
    public const int Capacity = 64 * 1024;
    private readonly Queue<byte> _typed = new();

    public string Status => "8-bit";

    public void Receive(byte value)
    {
        // The link records everything the computer sends; the terminal has nothing to answer.
    }

    public bool Send(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        // A line ends with CR, as the Enter key of a terminal sends it.
        var line = text.Replace("\r\n", "\r", StringComparison.Ordinal).Replace('\n', '\r');
        if (line.Any(c => c > 0xFF) || _typed.Count + line.Length > Capacity) return false;
        foreach (var character in line) _typed.Enqueue((byte)character);
        return true;
    }

    public bool TryRead(out byte value) => _typed.TryDequeue(out value);

    public void Dispose() => _typed.Clear();
}

public sealed class LoopbackPeripheralFactory : ISerialPeripheralFactory
{
    public string Id => "loopback";

    public string NameKey => "Serial_Device_Loopback";

    public ISerialPeripheral Create() => new LoopbackPeripheral();
}

public sealed class TerminalPeripheralFactory : ISerialPeripheralFactory
{
    public string Id => "terminal";

    public string NameKey => "Serial_Device_Terminal";

    public ISerialPeripheral Create() => new TerminalPeripheral();
}
