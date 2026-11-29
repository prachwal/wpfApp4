using System.Text;

namespace WpfApp4.Services;

/// <summary>
/// The device at the far end of a virtual RS-232 cable. Modules register an <see cref="ISerialPeripheralFactory"/> to
/// add one; every emulated machine with a serial port can then plug it in. Calls come from one thread at a time.
/// </summary>
public interface ISerialPeripheral : IDisposable
{
    /// <summary>Short state for the user, for example "online: host:23".</summary>
    string Status { get; }

    /// <summary>A byte the computer sent.</summary>
    void Receive(byte value);

    /// <summary>The next byte for the computer, if the device has one.</summary>
    bool TryRead(out byte value);
}

/// <summary>A device the user can type into.</summary>
public interface ISerialTextInput
{
    /// <summary>Queues the text for the computer; false (nothing queued) when it does not fit or is not 8-bit.</summary>
    bool Send(string text);
}

public interface ISerialPeripheralFactory
{
    string Id { get; }

    /// <summary>Resource key of the name shown to the user.</summary>
    string NameKey { get; }

    ISerialPeripheral Create();
}

/// <summary>
/// One machine's serial cable: the chosen device, the bytes travelling both ways and a transcript of what the computer
/// sent. Safe to use from the emulation thread and the user interface at once.
/// </summary>
public sealed class SerialLink : IDisposable
{
    public const int MaxTranscript = 64 * 1024;

    private readonly Lock _gate = new();
    private readonly StringBuilder _transcript = new();
    private ISerialPeripheral? _peripheral;
    private byte? _waiting;
    private bool _lastWasReturn;
    private long _version;

    public SerialLink(IEnumerable<ISerialPeripheralFactory> factories)
    {
        ArgumentNullException.ThrowIfNull(factories);
        Factories = [.. factories];
    }

    public IReadOnlyList<ISerialPeripheralFactory> Factories { get; }

    /// <summary>Null when nothing is plugged in.</summary>
    public string? AttachedId { get; private set; }

    /// <summary>Grows whenever the transcript changes.</summary>
    public long Version => Interlocked.Read(ref _version);

    public string Status
    {
        get
        {
            lock (_gate)
            {
                return _peripheral?.Status ?? string.Empty;
            }
        }
    }

    public bool AcceptsText
    {
        get
        {
            lock (_gate)
            {
                return _peripheral is ISerialTextInput;
            }
        }
    }

    /// <summary>Plugs in another device; null or empty unplugs. False for an unknown id.</summary>
    public bool Attach(string? id)
    {
        var factory = Factories.FirstOrDefault(f => string.Equals(f.Id, id, StringComparison.OrdinalIgnoreCase));
        if (factory is null && !string.IsNullOrEmpty(id))
        {
            return false;
        }

        lock (_gate)
        {
            if (factory?.Id == AttachedId)
            {
                return true;
            }

            _peripheral?.Dispose();
            _peripheral = factory?.Create();
            _waiting = null;
            AttachedId = factory?.Id;
        }

        return true;
    }

    public bool Send(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        lock (_gate)
        {
            return _peripheral is ISerialTextInput input && input.Send(text);
        }
    }

    public void FromMachine(byte value)
    {
        lock (_gate)
        {
            Record(value);
            _peripheral?.Receive(value);
        }
    }

    /// <summary>
    /// Offers the device's bytes to the computer. <paramref name="deliver"/> returns false when the computer has no
    /// room; that byte is offered again next time, so nothing is lost.
    /// </summary>
    public void Pump(Func<byte, bool> deliver)
    {
        ArgumentNullException.ThrowIfNull(deliver);
        lock (_gate)
        {
            while (_peripheral is not null)
            {
                if (_waiting is null)
                {
                    if (!_peripheral.TryRead(out var next)) return;
                    _waiting = next;
                }

                if (!deliver(_waiting.Value)) return;
                _waiting = null;
            }
        }
    }

    public string ReadTranscript()
    {
        lock (_gate)
        {
            return _transcript.ToString();
        }
    }

    public void ClearTranscript()
    {
        lock (_gate)
        {
            _ = _transcript.Clear();
            _ = Interlocked.Increment(ref _version);
        }
    }

    public void Dispose()
    {
        _ = Attach(null);
    }

    // CR and CR LF become one line break; other control bytes show as a dot.
    private void Record(byte value)
    {
        var afterReturn = _lastWasReturn;
        _lastWasReturn = value == '\r';
        if (value == '\n' && afterReturn) return;
        _ = _transcript.Append(value switch
        {
            (byte)'\r' or (byte)'\n' => '\n',
            >= 32 and < 127 or >= 160 => (char)value,
            _ => '·',
        });
        if (_transcript.Length > MaxTranscript)
        {
            _ = _transcript.Remove(0, _transcript.Length - MaxTranscript);
        }

        _ = Interlocked.Increment(ref _version);
    }
}

/// <summary>A device the cable can lead to, for lists in the user interface and over MCP.</summary>
public sealed record SerialDeviceOption(string Id, string Name);

/// <summary>A machine's serial port as the user and MCP see it.</summary>
public interface IEmulatorSerialController
{
    /// <summary>False while the current model has no serial port.</summary>
    bool IsSerialAvailable { get; }

    IReadOnlyList<SerialDeviceOption> SerialDevices { get; }

    string? AttachedSerialDevice { get; }

    string SerialStatus { get; }

    /// <summary>Plugs a device in; null or empty unplugs. False for an unknown id or without a port.</summary>
    bool AttachSerialDevice(string? id);

    /// <summary>Types into the attached device; false unless it is one that takes text.</summary>
    bool SendSerial(string text);

    /// <summary>What the computer has sent, with line breaks.</summary>
    string ReadSerialOutput();

    void ClearSerialOutput();
}

/// <summary>Implemented by emulator view models that have a serial port.</summary>
public interface IEmulatorSerialHost
{
    IEmulatorSerialController SerialController { get; }
}

/// <summary>
/// The computer's end of the cable. A machine session calls <see cref="Serve"/> from its emulation loop with the port of
/// the running machine; the socket follows when another machine is built.
/// </summary>
public sealed class SerialSocket
{
    private object? _port;
    private SerialLink? _wired;
    private Action? _unplug;

    public SerialLink? Link { get; set; }

    /// <param name="port">The running machine's serial port, or null when the model has none.</param>
    /// <param name="listen">Subscribes to the bytes the port sends and returns how to unsubscribe.</param>
    /// <param name="deliver">Offers one byte to the port; false when it has no room yet.</param>
    public void Serve(object? port, Func<Action<byte>, Action> listen, Func<byte, bool> deliver)
    {
        ArgumentNullException.ThrowIfNull(listen);
        ArgumentNullException.ThrowIfNull(deliver);
        if (!ReferenceEquals(port, _port) || !ReferenceEquals(Link, _wired))
        {
            _unplug?.Invoke();
            _port = port;
            _wired = Link;
            _unplug = port is null || Link is null ? null : listen(Link.FromMachine);
        }

        if (port is not null)
        {
            Link?.Pump(deliver);
        }
    }
}
