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
