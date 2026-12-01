using System.Runtime.InteropServices;
using System.Text;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.C64;

/// <summary>Transmisja ramek WiC64 przez port użytkownika C64.</summary>
/// <remarks>Protokół i uzgadnianie: https://github.com/WiC64-Team/wic64-firmware/blob/master/wic64/userport.cpp</remarks>
public sealed class WiC64UserPort : IDevice, IDisposable
{
    private readonly IC64UserPort _port;
    private readonly int _clockHz;
    private readonly List<byte> _request = [];
    private readonly WiC64HttpTransport _http;
    private readonly WiC64TcpTransport _tcp;
    private CancellationTokenSource? _pendingCancellation;
    private Task<byte[]>? _pending;
    private const int MaxUrlLength = 2000;
    private const string DefaultServer = "http://x.wic64.net/prg/";
    private const string VirtualMac = "02:00:00:00:00:01";
    private static readonly int[] Timezones = [0, 0, 3600, 7200, 7200, 10800, 12600, 14400,
        18000, 19800, 21600, 25200, 28800, 32400, 34200, 36000, 39600, 43200,
        -39600, -36000, -32400, -28800, -25200, -25200, -21600, -18000, -18000,
        -14400, -12600, -10800, -10800, -3600];
    private string _server = DefaultServer;
    private int _timezoneSeconds;
    private int _remoteTimeoutSeconds = 5;
    private int _nextTransferTimeout = 1;
    private int _transferTimeout = 1;
    private long _transferRemaining;
    private string? _postUrl;
    private byte[] _response = [];
    private int _expected = -1;
    private long _discardRemaining;
    private int _headerSize = 4;
    private bool _extended;
    private bool _legacy;
    private bool _legacyPrg;
    private int _position;
    private int _flagCycles;
    private bool _ready;
    private bool _waitingForTurnaround;
    private bool _disposed;
    private string _error = "";

    public WiC64UserPort(IC64UserPort port, WiC64HttpTransport? http = null, WiC64TcpTransport? tcp = null, int clockHz = 985248)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(clockHz);
        _port = port;
        _clockHz = clockHz;
        _http = http ?? new WiC64HttpTransport();
        _tcp = tcp ?? new WiC64TcpTransport();
        _port.PcPulsed += OnPcPulsed;
        _port.Pa2PinChanged += OnDirectionChanged;
    }

    public string Name => "WiC64";
    public byte? LastCommand { get; private set; }
    public string? LastAddress { get; private set; }
    public byte? LastStatus { get; private set; }
    public bool IsBusy => _pending is not null;

    public void Reset()
    {
        CancelPending();
        _tcp.Close();
        _postUrl = null;
        _server = DefaultServer;
        _timezoneSeconds = 0;
        _remoteTimeoutSeconds = 5;
        _nextTransferTimeout = _transferTimeout = 1;
        _transferRemaining = 0;
        _request.Clear();
        _response = [];
        _expected = -1;
        _discardRemaining = 0;
        _position = _flagCycles = 0;
        _ready = _waitingForTurnaround = false;
        _error = "";
        LastCommand = LastStatus = null;
        LastAddress = null;
        _port.SetPortBInput(0xFF);
        _port.SetFlag2Input(true);
    }

    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        if (_transferRemaining > 0 && _pending is null)
        {
            _transferRemaining -= cycles;
            if (_transferRemaining <= 0)
            {
                _request.Clear();
                _response = [];
                _expected = -1;
                _discardRemaining = 0;
                _ready = _waitingForTurnaround = false;
                _port.SetPortBInput(0xFF);
                _port.SetFlag2Input(true);
                _flagCycles = 0;
            }
        }
        if (_pending is { IsCompleted: true } pending)
        {
            _pending = null;
            _pendingCancellation?.Dispose();
            _pendingCancellation = null;
            if (pending.IsCompletedSuccessfully) SetResponse(0, pending.Result);
            else
            {
                bool serverError = pending.Exception?.GetBaseException() is HttpRequestException { StatusCode: not null };
                _error = serverError ? "HTTP server error" : "Network request failed";
                SetResponse(serverError ? (byte)5 : (byte)4, []);
            }
            if (!_port.Pa2PinHigh) { _waitingForTurnaround = true; PulseFlag(); }
        }
        if (_flagCycles == 0) return;
        if (cycles < _flagCycles) { _flagCycles -= (int)cycles; return; }
        _flagCycles = 0;
        _port.SetFlag2Input(true);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _port.PcPulsed -= OnPcPulsed;
        _port.Pa2PinChanged -= OnDirectionChanged;
        Reset();
        _disposed = true;
    }

    private void OnDirectionChanged(bool sending)
    {
        if (!sending && !_ready && _pending is null && _request.Count != 0)
        {
            _error = _discardRemaining == 0 ? "Incomplete request" : "Request too large";
            SetResponse(2, []);
        }
        if (!sending && _ready)
        {
            _waitingForTurnaround = true;
            PulseFlag();
        }
        else if (sending)
        {
            // Nowe żądanie przerywa nieodebraną do końca odpowiedź.
            CancelPending();
            _ready = _waitingForTurnaround = false;
            _request.Clear();
            _response = [];
            _expected = -1;
            _discardRemaining = 0;
            _transferRemaining = 0;
            _port.SetPortBInput(0xFF);
        }
    }

    private void OnPcPulsed()
    {
        if (_port.Pa2PinHigh)
        {
            if (_ready || _pending is not null) return;
            byte value = _port.PortBPins;
            if (_request.Count == 0)
            {
                if (value != (byte)'R' && value != (byte)'E' && value != (byte)'W') return;
                _transferTimeout = _nextTransferTimeout;
                _nextTransferTimeout = 1;
            }
            _transferRemaining = (long)_clockHz * _transferTimeout;
            if (_discardRemaining > 0)
            {
                if (--_discardRemaining == 0) SetResponse(2, []);
                PulseFlag();
                return;
            }
            if (_request.Count == 0)
            {
                LastCommand = LastStatus = null;
                LastAddress = null;
                _legacy = value == (byte)'W';
                _legacyPrg = false;
                _extended = value == (byte)'E';
                _headerSize = _extended ? 6 : 4;
            }
            _request.Add(value);
            if (_request.Count == _headerSize)
            {
                LastCommand = _request[_legacy ? 3 : 1];
                LastAddress = null;
                LastStatus = null;
                long length = _legacy
                    ? (_request[1] | ((long)_request[2] << 8)) - 4
                    : _request[2] | ((long)_request[3] << 8);
                if (length < 0)
                {
                    _error = "Invalid request length";
                    SetResponse(2, []);
                    PulseFlag();
                    return;
                }
                if (_extended) length |= ((long)_request[4] << 16) | ((long)_request[5] << 24);
                if (length > 16 * 1024 * 1024)
                {
                    _error = "Request too large";
                    _discardRemaining = length;
                }
                else _expected = _headerSize + (int)length;
            }
            if (_request.Count == _expected) PrepareResponse();
            PulseFlag();
        }
        else if (_ready)
        {
            _transferRemaining = (long)_clockHz * _transferTimeout;
            if (_waitingForTurnaround)
            {
                _waitingForTurnaround = false;
                _position = 0;
            }
            else
            {
                _position++;
            }

            if (_position < _response.Length)
            {
                _port.SetPortBInput(_response[_position]);
                PulseFlag();
            }
            else
            {
                _ready = false;
                _request.Clear();
                _expected = -1;
                _transferRemaining = 0;
                _port.SetPortBInput(0xFF);
            }
        }
    }

    private void PrepareResponse()
    {
        byte status = 0;
        byte[] payload;
        byte command = _request[_legacy ? 3 : 1];
        int remoteTimeout = _remoteTimeoutSeconds;
        if (command != 0x32) _remoteTimeoutSeconds = 5;
        try
        {
            if (_extended && command is not (0x01 or 0x0F or 0x28 or 0x2B))
            {
                _error = "Unsupported extended command";
                SetResponse(2, []);
                return;
            }
            switch (command)
            {
                case 0x00: payload = System.Text.Encoding.ASCII.GetBytes("2.0.0\0"); break;
                case 0x26: payload = [2, 0, 0, 0]; break;
                case 0x06: payload = AsciiString("192.0.2.1"); break;
                case 0x08:
                    if (_request.Count - _headerSize > MaxUrlLength)
                    { status = 2; _error = "Server URL too long"; payload = []; break; }
                    _server = Encoding.ASCII.GetString(CollectionsMarshal.AsSpan(_request)[_headerSize..]);
                    if (_server.Length == 0) _server = DefaultServer;
                    payload = [];
                    break;
                case 0x10: payload = AsciiString("WiC64 emulator"); break;
                case 0x11: payload = AsciiString("-50dBm"); break;
                case 0x12: payload = AsciiString(_server); break;
                case 0x14: payload = AsciiString(VirtualMac); break;
                case 0x15:
                    payload = AsciiString(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromSeconds(_timezoneSeconds))
                        .ToString("HH:mm:ss dd-MM-yyyy", System.Globalization.CultureInfo.InvariantCulture));
                    break;
                case 0x16:
                    if (_request.Count != _headerSize + 2 || _request[_headerSize] is < (byte)'0' or > (byte)'9' ||
                        _request[_headerSize + 1] is < (byte)'0' or > (byte)'9')
                    { status = 2; _error = "Invalid timezone"; payload = []; break; }
                    int zone = _request[_headerSize] - '0' + 10 * (_request[_headerSize + 1] - '0');
                    if (zone >= Timezones.Length) { status = 2; _error = "Invalid timezone"; payload = []; break; }
                    _timezoneSeconds = Timezones[zone];
                    payload = [];
                    break;
                case 0x17: payload = AsciiString(_timezoneSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture)); break;
                case 0x2C: payload = []; break;
                case 0x2F: payload = [0]; break;
                case 0x2D:
                    if (_request.Count != _headerSize + 1 || _request[_headerSize] == 0)
                    { status = 2; _error = "Invalid timeout"; payload = []; break; }
                    _nextTransferTimeout = _request[_headerSize];
                    payload = [];
                    break;
                case 0x32:
                    if (_request.Count != _headerSize + 1 || _request[_headerSize] == 0)
                    { status = 2; _error = "Invalid timeout"; payload = []; break; }
                    _remoteTimeoutSeconds = _request[_headerSize];
                    payload = [];
                    break;
                case 0xFE: payload = [.. _request.Skip(_headerSize)]; break;
                case 0x28:
                    _postUrl = DecodeUrl(CollectionsMarshal.AsSpan(_request)[_headerSize..], false);
                    LastAddress = _postUrl;
                    if (_postUrl is null) { status = 2; _error = "Malformed URL"; }
                    payload = [];
                    break;
                case 0x01:
                case 0x0F:
                case 0x2B:
                    string? address = command == 0x2B ? _postUrl :
                        DecodeUrl(CollectionsMarshal.AsSpan(_request)[_headerSize..], command == 0x0F);
                    LastAddress = address;
                    if (address is null || !Uri.TryCreate(address, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
                    { status = 2; _error = "Malformed URL"; payload = []; break; }
                    _legacyPrg = _legacy && command is 0x01 or 0x0F && address.EndsWith(".prg", StringComparison.Ordinal);
                    _pendingCancellation = new CancellationTokenSource(TimeSpan.FromSeconds(remoteTimeout));
                    _pending = _http.SendAsync(uri, command == 0x2B ? [.. _request.Skip(_headerSize)] : null, _pendingCancellation.Token, _extended, _legacy);
                    return;
                case 0x21:
                    string target = System.Text.Encoding.ASCII.GetString([.. _request.Skip(_headerSize)]);
                    LastAddress = target;
                    if (!Uri.TryCreate("tcp://" + target, UriKind.Absolute, out var tcpUri) || tcpUri.Port is <= 0 or > 65535 || tcpUri.AbsolutePath != "/")
                    { status = 2; _error = "Malformed TCP address"; payload = []; break; }
                    _pendingCancellation = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                    _pending = _tcp.OpenAsync(tcpUri.Host, tcpUri.Port, _pendingCancellation.Token);
                    return;
                case 0x22: payload = _tcp.Read(); break;
                case 0x23:
                    _pendingCancellation = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                    _pending = _tcp.WriteAsync([.. _request.Skip(_headerSize)], _pendingCancellation.Token);
                    return;
                case 0x2E: _tcp.Close(); payload = []; break;
                case 0x30:
                    int available = _tcp.Available();
                    payload = [(byte)available, (byte)(available >> 8)];
                    break;
                case 0x31: status = 1; _error = "WiC64 is emulated"; payload = []; break;
                case 0x2A:
                    bool uppercase = _request.Count > _headerSize && _request[_headerSize] != 0;
                    payload = AsciiString(_error);
                    for (int i = 0; i < payload.Length; i++)
                    {
                        byte c = payload[i];
                        if (c is >= (byte)'a' and <= (byte)'z') payload[i] = (byte)(c - 32);
                        else if (!uppercase && c is >= (byte)'A' and <= (byte)'Z') payload[i] = (byte)(c + 128);
                    }
                    break;
                default: status = 2; _error = "Command not implemented"; payload = []; break;
            }
        }
        catch (Exception ex) when (ex is IOException or System.Net.Sockets.SocketException or ObjectDisposedException)
        {
            status = 4;
            _error = "TCP connection closed";
            payload = [];
        }
        SetResponse(status, payload);
    }

    private static byte[] AsciiString(string value) => System.Text.Encoding.ASCII.GetBytes(value + "\0");

    private string? DecodeUrl(ReadOnlySpan<byte> bytes, bool encoded)
    {
        var result = new StringBuilder();
        for (int i = 0; i < bytes.Length; i++)
        {
            if (encoded && bytes[i] == '<' && i + 1 < bytes.Length && bytes[i + 1] == '$')
            {
                if (i + 3 >= bytes.Length) return null;
                int length = bytes[i + 2] | (bytes[i + 3] << 8);
                i += 4;
                if (length > bytes.Length - i || 2 * length > MaxUrlLength - result.Length) return null;
                result.Append(Convert.ToHexString(bytes.Slice(i, length)));
                i += length - 1;
            }
            else if (bytes[i..].StartsWith("%ser"u8))
            {
                result.Append(_server);
                i += 3;
            }
            else if (bytes[i..].StartsWith("%mac"u8))
            {
                result.Append("020000000001");
                i += 3;
            }
            else if (i == 0 && bytes[i] == '!') result.Append(_server);
            else if (bytes[i] != ' ') result.Append((char)bytes[i]);
            if (result.Length > MaxUrlLength) return null;
        }
        return result.ToString();
    }

    private void SetResponse(byte status, byte[] payload)
    {
        LastStatus = status;
        if (_legacy && status != 0)
        {
            string message = LastCommand switch
            {
                0x01 or 0x0F or 0x28 or 0x2B => "!0",
                0x21 when status == 2 => "!0",
                0x21 or 0x22 or 0x23 or 0x30 => "!E",
                _ => _error
            };
            payload = System.Text.Encoding.ASCII.GetBytes(message);
        }
        else if (_legacy && LastCommand is 0x21 or 0x23 or 0x2E)
        {
            payload = [(byte)'0'];
        }
        int responseHeaderSize = _legacy ? 2 : _extended ? 5 : 3;
        _response = new byte[responseHeaderSize + payload.Length];
        if (_legacy)
        {
            int reportedLength = _legacyPrg && status == 0 && payload.Length > 2 ? payload.Length - 2 : payload.Length;
            _response[0] = (byte)(reportedLength >> 8);
            _response[1] = (byte)reportedLength;
        }
        else
        {
            _response[0] = status;
            _response[1] = (byte)payload.Length;
            _response[2] = (byte)(payload.Length >> 8);
            if (_extended)
            {
                _response[3] = (byte)(payload.Length >> 16);
                _response[4] = (byte)(payload.Length >> 24);
            }
        }
        payload.CopyTo(_response, responseHeaderSize);
        _ready = true;
    }

    private void CancelPending()
    {
        _pendingCancellation?.Cancel();
        _pendingCancellation?.Dispose();
        _pendingCancellation = null;
        _pending = null;
    }

    private void PulseFlag()
    {
        _port.SetFlag2Input(false);
        _flagCycles = 5;
    }
}
