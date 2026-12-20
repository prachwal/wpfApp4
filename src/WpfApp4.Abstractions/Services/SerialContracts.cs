using System.Text;
using WpfApp4.Emu.Abstractions.Serial;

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

/// <summary>A device that drives or watches the control lines. Without it a device holds CTS, DSR and DCD active.</summary>
public interface ISerialModemLines
{
    SerialDeviceLines Lines { get; }

    void OnComputerLines(SerialControlLines lines);
}

/// <summary>A device told the cable's line settings when it is plugged in and whenever they change (a modem reports its connect speed).</summary>
public interface ISerialLineSettingsAware
{
    void OnLineSettings(SerialLineSettings settings);
}

/// <summary>Marks a plug that is only wire: TXD to RXD.</summary>
public interface ISerialWirePlug;

/// <summary>
/// A device that keeps its bytes in host files the user picks. The panel's file dialogs and the file dialog answer over MCP
/// set the paths. Files are never truncated: the output is appended to, and the input is read from its start.
/// </summary>
public interface ISerialFileDevice
{
    /// <summary>The full path the computer's bytes are appended to, or null.</summary>
    string? OutputPath { get; }

    /// <summary>The full path the bytes for the computer are read from, or null.</summary>
    string? InputPath { get; }

    /// <summary>Opens the output file for appending (created when missing); null closes it. False, with the previous file kept, when it cannot be written.</summary>
    bool SetOutputPath(string? path);

    /// <summary>Opens the input file for reading; null closes it. False, with the previous file kept, when it cannot be read.</summary>
    bool SetInputPath(string? path);
}

/// <summary>
/// A device that may call the network. It starts without the user's consent; only the serial panel's switch turns it on.
/// MCP has no action that sets it, and it is reported read-only. Plugging the device in again starts it at off.
/// </summary>
public interface ISerialNetworkConsent
{
    /// <summary>True when the device can call the network at all; the panel shows the switch only then.</summary>
    bool CanCallNetwork { get; }

    /// <summary>True once the user has allowed network connections for this plug.</summary>
    bool NetworkConsent { get; }

    /// <summary>True when the last dial was refused for lack of consent; the next dial clears it.</summary>
    bool DialRefused { get; }

    /// <summary>Called by the serial panel only. Switching consent off also hangs up a call in progress.</summary>
    void SetNetworkConsent(bool allowed);
}

public sealed record SerialLineSnapshot(bool Dtr, bool Rts, bool Cts, bool Dsr, bool Dcd, bool Ri);

/// <summary>The port kind that last served the cable: <see cref="Bytes"/> passes bytes only, <see cref="Lines"/> applies the line settings.</summary>
public enum SerialRoute { Unknown, Bytes, Lines }

/// <summary>The line speeds and formats the Port RS-232 panel offers; MCP accepts only these.</summary>
public static class SerialLineOptions
{
    public static IReadOnlyList<int> BaudRates { get; } = [50, 110, 300, 600, 1200, 2400, 4800, 9600, 19200, 38400, 57600, 115200, 230400];

    public static IReadOnlyList<string> Formats { get; } = ["8N1", "8N2", "8E1", "8O1", "7E1", "7O1", "7N2"];
}

/// <summary>The C64 serial interface ids (<see cref="ISerialInterfaceSelector"/>). MCP accepts exactly these; the C64 module must offer the same list.</summary>
public static class SerialInterfaceIds
{
    public static IReadOnlyList<string> C64 { get; } = ["none", "userport", "up9600", "swiftlink-de", "swiftlink-df", "turbo232-de", "turbo232-df"];
}

/// <summary>The line format the far end uses and whether RTS/CTS flow control is honored.</summary>
public sealed record SerialConfiguration(int Baud, string Format, bool RtsCtsFlow);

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

/// <summary>For machines with more than one way of getting a serial port (for example the C64 user port or a SwiftLink cartridge).</summary>
public interface ISerialInterfaceSelector
{
    /// <summary>The ids the machine offers, in the order the panel lists them.</summary>
    IReadOnlyList<string> InterfaceIds { get; }

    /// <summary>The id of the interface in use now.</summary>
    string CurrentInterfaceId { get; }

    /// <summary>Switches to the interface; false for an unknown id, which changes nothing.</summary>
    bool SelectInterface(string id);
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
    private SerialLineSettings _settings = SerialLineSettings.Default;
    private bool _rtsCtsFlow;
    private long _framingErrors;
    private long _parityErrors;
    private SerialControlLines _computerLines;
    private SerialRoute _route;
    private long _attachGeneration;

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

    /// <summary>The line format the far end uses. The computer's own format is set on its chip.</summary>
    public SerialLineSettings Settings
    {
        get
        {
            lock (_gate)
            {
                return _settings;
            }
        }
    }

    /// <summary>Whether the machine honors the computer's RTS as flow control.</summary>
    public bool RtsCtsFlow
    {
        get
        {
            lock (_gate)
            {
                return _rtsCtsFlow;
            }
        }
    }

    /// <summary>Characters from the computer whose frame was wrong; counted since the cable was made.</summary>
    public long FramingErrors
    {
        get
        {
            lock (_gate)
            {
                return _framingErrors;
            }
        }
    }

    public long ParityErrors
    {
        get
        {
            lock (_gate)
            {
                return _parityErrors;
            }
        }
    }

    /// <summary>The last state of both ends. Device lines read false without a device.</summary>
    public SerialLineSnapshot Lines
    {
        get
        {
            lock (_gate)
            {
                var device = DeviceLinesCore() ?? default;
                return new SerialLineSnapshot(_computerLines.Dtr, _computerLines.Rts, device.Cts, device.Dsr, device.Dcd, device.Ri);
            }
        }
    }

    /// <summary>True when the last port served was a line-aware one (<see cref="SerialSocket.Serve(ISerialMachinePort?)"/>).</summary>
    public bool UsesLineSettings => Route == SerialRoute.Lines;

    /// <summary>Which kind of port the machine last served the cable with; <see cref="SerialRoute.Unknown"/> before any frame.</summary>
    public SerialRoute Route
    {
        get
        {
            lock (_gate)
            {
                return _route;
            }
        }
    }

    /// <summary>What the device drives on the cable; null without a device.</summary>
    public SerialDeviceLines? DeviceLines
    {
        get
        {
            lock (_gate)
            {
                return DeviceLinesCore();
            }
        }
    }

    /// <summary>The plugged device when it is a <typeparamref name="T"/>, otherwise null.</summary>
    public T? AttachedPeripheral<T>() where T : class
    {
        lock (_gate)
        {
            return _peripheral as T;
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
            _attachGeneration++;
            if (_peripheral is ISerialLineSettingsAware aware) aware.OnLineSettings(_settings);
        }

        return true;
    }

    /// <summary>Sets the line format and whether RTS/CTS flow control is honored. Takes effect from the next frame.</summary>
    public void Configure(SerialLineSettings settings, bool rtsCtsFlow)
    {
        ArgumentNullException.ThrowIfNull(settings);
        // The record constructor does not check; a baud rate of 0 would divide by zero in the port.
        if (!SerialLineSettings.TryParse(settings.Baud, settings.Format, out _))
        {
            throw new ArgumentException("The line settings are outside what the cable carries.", nameof(settings));
        }

        lock (_gate)
        {
            _settings = settings;
            _rtsCtsFlow = rtsCtsFlow;
            if (_peripheral is ISerialLineSettingsAware aware) aware.OnLineSettings(settings);
        }
    }

    /// <summary>What a line-aware port takes from the cable, read in one step so that an Attach cannot land between the reads.</summary>
    internal readonly record struct PortView(long AttachGeneration, SerialLineSettings Settings, bool RtsCtsFlow, bool WiredAsPlug, SerialDeviceLines? DeviceLines);

    internal PortView ReadForPort()
    {
        lock (_gate)
        {
            return new PortView(_attachGeneration, _settings, _rtsCtsFlow, _peripheral is ISerialWirePlug, DeviceLinesCore());
        }
    }

    /// <summary>Records the computer's control lines and passes them to a device that watches them.</summary>
    public void SetComputerLines(SerialControlLines lines)
    {
        lock (_gate)
        {
            _computerLines = lines;
            if (_peripheral is ISerialModemLines modem)
            {
                modem.OnComputerLines(lines);
            }
        }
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
    /// A character from the computer with its frame check. A plug that is only wire gets no <c>Receive</c>: the
    /// character went straight back inside the port.
    /// </summary>
    public void FromMachine(SerialByte received)
    {
        lock (_gate)
        {
            if (received.FramingError) _framingErrors++;
            if (received.ParityError) _parityErrors++;
            Record(received.Value);
            if (_peripheral is not ISerialWirePlug)
            {
                _peripheral?.Receive(received.Value);
            }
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

    /// <summary>Set by the socket: whether the port it serves is line-aware.</summary>
    internal void SetRoute(SerialRoute route)
    {
        lock (_gate)
        {
            _route = route;
        }
    }

    /// <summary>True when the plugged device is only wire, so the port must loop its own transmit back.</summary>
    internal bool WiredAsPlug
    {
        get
        {
            lock (_gate)
            {
                return _peripheral is ISerialWirePlug;
            }
        }
    }

    // Must be called under the gate. A device that does not watch the lines holds CTS, DSR and DCD active.
    private SerialDeviceLines? DeviceLinesCore() => _peripheral switch
    {
        null => null,
        ISerialModemLines modem => modem.Lines,
        _ => new SerialDeviceLines(true, true, true, false),
    };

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

    /// <summary>The line format and flow control the cable carries to the device.</summary>
    SerialConfiguration Configuration { get; }

    /// <summary>Sets the line format and flow control. False without a port or for values the cable cannot carry.</summary>
    bool ConfigureSerial(int baud, string format, bool rtsCts);

    /// <summary>The control lines of both ends of the cable.</summary>
    SerialLineSnapshot SerialLines { get; }

    /// <summary>Characters from the computer whose frame was wrong, counted since the cable was made.</summary>
    long FramingErrors { get; }

    /// <summary>Characters from the computer whose parity was wrong, counted since the cable was made.</summary>
    long ParityErrors { get; }

    /// <summary>True when the machine's port applies the line settings; false when it passes bytes only.</summary>
    bool UsesLineSettings { get; }

    /// <summary>The interfaces the machine can use for its serial port; empty when the machine has no choice.</summary>
    IReadOnlyList<SerialDeviceOption> SerialInterfaces { get; }

    /// <summary>The id of the interface in use; null when the machine has no choice.</summary>
    string? SerialInterface { get; }

    /// <summary>Switches the serial interface, which rebuilds the machine. False for an unknown id or without a choice.</summary>
    bool SelectSerialInterface(string id);

    /// <summary>Whether the attached device may call the network: true or false when it has that switch, null otherwise. Read-only; no MCP action sets it.</summary>
    bool? NetworkConsent { get; }
}

/// <summary>Implemented by emulator view models that have a serial port.</summary>
public interface IEmulatorSerialHost
{
    IEmulatorSerialController SerialController { get; }
}

/// <summary>Machines with multiple independent serial cables.</summary>
public interface IEmulatorMultiSerialHost : IEmulatorSerialHost
{
    IReadOnlyDictionary<string, IEmulatorSerialController> SerialControllers { get; }
}

/// <summary>
/// The computer's end of the cable. A machine session calls <see cref="Serve(ISerialMachinePort?)"/> or
/// <see cref="Serve(object?, Func{Action{byte}, Action}, Func{byte, bool})"/> from its emulation loop with the port of
/// the running machine; the socket follows when another machine is built.
/// </summary>
public sealed class SerialSocket
{
    private object? _port;
    private SerialLink? _wired;
    private Action? _unplug;

    private ISerialMachinePort? _linePort;
    private SerialLink? _lineLink;
    private Action<SerialByte>? _lineHandler;
    private long _lineAttachGeneration;

    // The link whose computer lines the last line port drove; cleared once they are lowered.
    private SerialLink? _drivenLink;

    public SerialLink? Link { get; set; }

    /// <param name="port">The running machine's serial port, or null when the model has none.</param>
    /// <param name="listen">Subscribes to the bytes the port sends and returns how to unsubscribe.</param>
    /// <param name="deliver">Offers one byte to the port; false when it has no room yet.</param>
    public void Serve(object? port, Func<Action<byte>, Action> listen, Func<byte, bool> deliver)
    {
        ArgumentNullException.ThrowIfNull(listen);
        ArgumentNullException.ThrowIfNull(deliver);
        UnplugLine();
        // A byte port drives no lines, so a line port that was driving them before this one hands the cable back lowered.
        LowerDrivenLines();
        if (!ReferenceEquals(port, _port) || !ReferenceEquals(Link, _wired))
        {
            _unplug?.Invoke();
            _port = port;
            _wired = Link;
            _unplug = port is null || Link is null ? null : listen(Link.FromMachine);
        }

        // Without a port the machine has nothing to serve, so the route stays as it was.
        if (port is not null)
        {
            Link?.Pump(deliver);
            Link?.SetRoute(SerialRoute.Bytes);
        }
    }

    /// <summary>
    /// The line-aware route: the port takes the cable's format, flow control, wire plug and control lines, and the
    /// device's lines and bytes go through it. Call it every frame; it does nothing new while the port and the link stay the same.
    /// </summary>
    public void Serve(ISerialMachinePort? port)
    {
        UnplugBytes();
        var link = Link;
        if (!ReferenceEquals(port, _linePort) || !ReferenceEquals(link, _lineLink))
        {
            UnplugLine();
            _linePort = port;
            _lineLink = link;
            if (port is not null && link is not null)
            {
                _lineHandler = link.FromMachine;
                port.FarReceived += _lineHandler;
            }
        }

        if (port is null)
        {
            LowerDrivenLines();
            return;
        }

        if (link is null)
        {
            port.SetDeviceLines(null);
            return;
        }

        link.SetRoute(SerialRoute.Lines);
        // The computer's lines go first so that a device which watches them reads the new state in this same call.
        link.SetComputerLines(port.ComputerLines);
        _drivenLink = link;
        var view = link.ReadForPort();
        // Counted, not compared by id: a device detached and attached again between two serves is still a new device.
        if (view.AttachGeneration != _lineAttachGeneration)
        {
            _lineAttachGeneration = view.AttachGeneration;
            port.DiscardPending();
        }

        port.FarSettings = view.Settings;
        port.HonorRts = view.RtsCtsFlow;
        port.WirePlug = view.WiredAsPlug;
        port.SetDeviceLines(view.DeviceLines);
        if (!port.WirePlug)
        {
            link.Pump(port.TrySendToComputer);
        }
    }

    private void UnplugLine()
    {
        if (_linePort is not null && _lineHandler is not null)
        {
            _linePort.FarReceived -= _lineHandler;
        }

        _linePort = null;
        _lineLink = null;
        _lineHandler = null;
    }

    // The port that drove the lines is gone: the computer end drops, so a modem sees DTR and RTS go low once.
    private void LowerDrivenLines()
    {
        if (_drivenLink is not null)
        {
            _drivenLink.SetComputerLines(default);
            _drivenLink = null;
        }
    }

    private void UnplugBytes()
    {
        _unplug?.Invoke();
        _port = null;
        _wired = null;
        _unplug = null;
    }
}
