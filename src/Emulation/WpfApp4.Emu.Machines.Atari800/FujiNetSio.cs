using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Atari800;

/// <summary>Adapter systemowego SIO do lokalnego FujiNet-PC.</summary>
internal sealed partial class FujiNetSio : IDisposable
{
    private readonly NetSioHub _hub;
    private readonly NetSioTransaction _transaction;
    private long _timeouts;

    public FujiNetSio(int port)
    {
        _hub = new NetSioHub(port);
        _transaction = new NetSioTransaction(_hub);
    }

    public bool Connected => _hub.Connected;
    public TimeSpan SynchronizationTimeout { set => _transaction.SynchronizationTimeout = value; }
    public int Port => _hub.Port;
    public string? LastFrame { get; private set; }
    public long Timeouts => Interlocked.Read(ref _timeouts);

    public int Execute(byte device, byte command, byte aux1, byte aux2, byte direction,
        ushort buffer, int length, int timeoutSeconds, IBus bus, CancellationToken cancellationToken)
    {
        LastFrame = $"{device:X2} {command:X2} {aux1:X2} {aux2:X2}";
        var data = new byte[length];
        if ((direction & 0x80) != 0)
            for (int i = 0; i < length; i++) data[i] = bus.Read((ushort)(buffer + i));

        int status = _transaction.ExecuteAsync(device, command, aux1, aux2, direction, data,
            TimeSpan.FromSeconds(Math.Max(1, timeoutSeconds)), cancellationToken).GetAwaiter().GetResult();
        if (status == 138) Interlocked.Increment(ref _timeouts);
        if (status == 1 && (direction & 0x40) != 0)
            for (int i = 0; i < length; i++) bus.Write((ushort)(buffer + i), data[i]);
        return status;
    }

    public void Reset() => _hub.Send(0xFF, []);

    public void Dispose() => _hub.DisposeAsync().AsTask().GetAwaiter().GetResult();
}
