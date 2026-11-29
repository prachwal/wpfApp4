using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading.Channels;
using WpfApp4.Services;

namespace WpfApp4.Modules.SerialDevices;

/// <summary>
/// A small part of the Hayes AT command set: AT, ATZ, ATE0/1, ATI, ATD/ATDT, ATH, ATO and "+++" with one second of
/// silence on both sides. Number 100 is a built-in echo service. Only a modem created with network access dials
/// <c>host:port</c> over TCP (raw bytes, no Telnet negotiation).
/// </summary>
public sealed class ModemPeripheral : ISerialPeripheral
{
    private const int Capacity = 64 * 1024;
    private const int MaxLine = 128;
    private const string EchoNumber = "100";
    private static readonly TimeSpan GuardTime = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan DialTimeout = TimeSpan.FromSeconds(10);

    private readonly Lock _gate = new();
    private readonly Queue<byte> _toComputer = new();
    private readonly StringBuilder _line = new();
    private readonly bool _allowNetwork;
    private readonly TimeProvider _clock;
    private Connection? _connection;
    private bool _echo = true;
    private bool _online;
    private bool _echoService;
    private long _lastByteAt;
    private int _plusCount;

    public ModemPeripheral(bool allowNetwork, TimeProvider? clock = null)
    {
        _allowNetwork = allowNetwork;
        _clock = clock ?? TimeProvider.System;
        // The line has been quiet "since before the call".
        _lastByteAt = _clock.GetTimestamp() - (long)(GuardTime.TotalSeconds * _clock.TimestampFrequency);
    }

    public string Status
    {
        get
        {
            lock (_gate)
            {
                var carrier = _echoService ? EchoNumber : _connection?.Target;
                return carrier is null ? "AT" : $"{(_online ? "CONNECT" : "AT")} · {carrier}";
            }
        }
    }

    public void Receive(byte value)
    {
        lock (_gate)
        {
            var now = _clock.GetTimestamp();
            var quiet = _clock.GetElapsedTime(_lastByteAt, now) >= GuardTime;
            _lastByteAt = now;
            if (_online)
            {
                _plusCount = value != (byte)'+' ? 0 : _plusCount > 0 ? _plusCount + 1 : quiet ? 1 : 0;
                if (_echoService) Enqueue(value);
                else _connection?.Send(value);
                return;
            }

            if (_echo) Enqueue(value);
            if (value == '\r')
            {
                var command = _line.ToString().Trim();
                _ = _line.Clear();
                Execute(command);
            }
            else if (value is 8 or 127)
            {
                if (_line.Length > 0) _line.Length--;
            }
            else if (value >= 32 && _line.Length < MaxLine)
            {
                _ = _line.Append((char)value);
            }
        }
    }

    public bool TryRead(out byte value)
    {
        lock (_gate)
        {
            if (_online && _plusCount == 3 && _clock.GetElapsedTime(_lastByteAt) >= GuardTime)
            {
                _plusCount = 0;
                _online = false;
                Answer("OK");
            }

            return _toComputer.TryDequeue(out value);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            HangUp();
            _toComputer.Clear();
        }
    }

    // A real modem ignores anything that is not an AT command.
    private void Execute(string command)
    {
        if (!command.StartsWith("AT", StringComparison.OrdinalIgnoreCase)) return;
        var body = command[2..].Trim().ToUpperInvariant();
        switch (body)
        {
            case "":
                Answer("OK");
                return;
            case "Z":
                HangUp();
                _echo = true;
                Answer("OK");
                return;
            case "E0" or "E1" or "E":
                _echo = body == "E1";
                Answer("OK");
                return;
            case "I":
                Answer("WpfApp4 virtual modem");
                Answer("OK");
                return;
            case "H" or "H0":
                HangUp();
                Answer("OK");
                return;
            case "O" or "O0":
                if (_echoService || _connection is { IsOpen: true })
                {
                    _online = true;
                    Answer("CONNECT");
                }
                else
                {
                    Answer("NO CARRIER");
                }

                return;
        }

        if (body.StartsWith('D'))
        {
            Dial(command[2..].Trim()[1..].Trim());
            return;
        }

        Answer("ERROR");
    }

    private void Dial(string number)
    {
        if (number.Length > 0 && number[0] is 'T' or 't' or 'P' or 'p') number = number[1..].Trim();
        HangUp();
        if (number == EchoNumber)
        {
            _echoService = _online = true;
            Answer("CONNECT 9600");
            return;
        }

        var colon = number.LastIndexOf(':');
        if (_allowNetwork && colon > 0
            && int.TryParse(number[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var port) && port is > 0 and <= 65535)
        {
            var connection = new Connection(this, number[..colon].Trim().ToLowerInvariant(), port);
            _connection = connection;
            connection.Open();
            return;
        }

        Answer("NO CARRIER");
    }

    private void HangUp()
    {
        _online = _echoService = false;
        _plusCount = 0;
        var connection = _connection;
        _connection = null;
        connection?.Dispose();
    }

    private void Answer(string text)
    {
        foreach (var value in Encoding.ASCII.GetBytes("\r\n" + text + "\r\n")) Enqueue(value);
    }

    private void Enqueue(byte value)
    {
        if (_toComputer.Count < Capacity) _toComputer.Enqueue(value);
    }

    /// <summary>One TCP call. All of it runs off the emulation thread; it reports back under the modem's lock.</summary>
    private sealed class Connection : IDisposable
    {
        private readonly ModemPeripheral _modem;
        private readonly string _host;
        private readonly int _port;
        private readonly CancellationTokenSource _stop = new();
        // Taken once: the source may be disposed while the call is still winding down.
        private readonly CancellationToken _stopping;
        private readonly Channel<byte> _outgoing = Channel.CreateBounded<byte>(Capacity);

        public Connection(ModemPeripheral modem, string host, int port)
        {
            (_modem, _host, _port) = (modem, host, port);
            _stopping = _stop.Token;
        }

        public string Target => $"{_host}:{_port}";

        public bool IsOpen { get; private set; }

        public void Send(byte value) => _ = _outgoing.Writer.TryWrite(value);

        public void Dispose()
        {
            _stop.Cancel();
            _stop.Dispose();
        }

        public void Open() => _ = Task.Run(RunAsync);

        private async Task RunAsync()
        {
            try
            {
                using var client = new TcpClient();
                using (var dialing = CancellationTokenSource.CreateLinkedTokenSource(_stopping))
                {
                    dialing.CancelAfter(DialTimeout);
                    await client.ConnectAsync(_host, _port, dialing.Token).ConfigureAwait(false);
                }

                var stream = client.GetStream();
                lock (_modem._gate)
                {
                    if (_modem._connection != this) return;
                    IsOpen = _modem._online = true;
                    _modem.Answer("CONNECT 9600");
                }

                var sending = SendAsync(stream);
                await ReceiveAsync(stream).ConfigureAwait(false);
                _ = _outgoing.Writer.TryComplete();
                await sending.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is SocketException or IOException or OperationCanceledException or ObjectDisposedException)
            {
                // Reported as a lost carrier below.
            }
            finally
            {
                lock (_modem._gate)
                {
                    // A call the user ended has already been forgotten by the modem and says nothing.
                    if (_modem._connection == this)
                    {
                        _modem._connection = null;
                        _modem._online = false;
                        _modem.Answer("NO CARRIER");
                        Dispose();
                    }
                }

                IsOpen = false;
            }
        }

        private async Task ReceiveAsync(NetworkStream stream)
        {
            var buffer = new byte[1024];
            int read;
            while ((read = await stream.ReadAsync(buffer, _stopping).ConfigureAwait(false)) > 0)
            {
                // The computer reads slowly; wait for room instead of dropping what the other side sent.
                while (true)
                {
                    lock (_modem._gate)
                    {
                        if (_modem._toComputer.Count + read <= Capacity)
                        {
                            for (var i = 0; i < read; i++) _modem._toComputer.Enqueue(buffer[i]);
                            break;
                        }
                    }

                    await Task.Delay(20, _stopping).ConfigureAwait(false);
                }
            }
        }

        private async Task SendAsync(NetworkStream stream)
        {
            try
            {
                while (await _outgoing.Reader.WaitToReadAsync(_stopping).ConfigureAwait(false))
                {
                    var pending = new List<byte>();
                    while (_outgoing.Reader.TryRead(out var value)) pending.Add(value);
                    await stream.WriteAsync(pending.ToArray(), _stopping).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
            {
                // The reading side notices the broken line and reports it.
            }
        }
    }
}

public sealed class ModemPeripheralFactory(bool allowNetwork) : ISerialPeripheralFactory
{
    public string Id => allowNetwork ? "modem-tcp" : "modem";

    public string NameKey => allowNetwork ? "Serial_Device_ModemTcp" : "Serial_Device_Modem";

    public ISerialPeripheral Create() => new ModemPeripheral(allowNetwork);
}
