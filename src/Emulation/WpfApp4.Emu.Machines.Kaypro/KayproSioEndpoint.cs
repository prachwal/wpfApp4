using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Console;
using WpfApp4.Emu.Devices.Z80Sio;

namespace WpfApp4.Emu.Machines.Kaypro;

/// <summary>
/// Kaypro II / 4 RS-232 serial console endpoint attached to Z80 SIO channel A.
/// </summary>
public sealed class KayproSioEndpoint : IConsoleEndpoint, IDevice
{
    private const int Capacity = 256;

    private readonly Lock _gate = new();
    private readonly Queue<byte> _pending = new();
    private readonly Z80Sio _sio;
    private TaskCompletionSource? _spaceWaiter;

    public KayproSioEndpoint(Z80Sio sio)
    {
        _sio = sio ?? throw new ArgumentNullException(nameof(sio));
        _sio.TransmitA += OnTransmit;
    }

    public event Action<byte>? OutputByte;

    public string Name => "Kaypro II RS-232";

    public bool TryEnqueueInput(byte value)
    {
        lock (_gate)
        {
            if (_pending.Count == Capacity)
            {
                return false;
            }

            _pending.Enqueue(value);
            return true;
        }
    }

    public ValueTask WaitForInputSpaceAsync(CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (_pending.Count < Capacity)
            {
                return ValueTask.CompletedTask;
            }

            _spaceWaiter ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            return new ValueTask(_spaceWaiter.Task.WaitAsync(cancellationToken));
        }
    }

    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        if (cycles == 0)
        {
            return;
        }

        while (true)
        {
            byte value;
            lock (_gate)
            {
                if (_pending.Count == 0)
                {
                    return;
                }

                value = _pending.Peek();
            }

            if (!_sio.CanReceive(0) || !_sio.TryReceive(0, value))
            {
                return;
            }

            TaskCompletionSource? waiter = null;
            lock (_gate)
            {
                _ = _pending.Dequeue();
                if (_spaceWaiter is not null)
                {
                    waiter = _spaceWaiter;
                    _spaceWaiter = null;
                }
            }

            _ = waiter?.TrySetResult();
        }
    }

    public void Reset()
    {
        TaskCompletionSource? waiter;
        lock (_gate)
        {
            _pending.Clear();
            waiter = _spaceWaiter;
            _spaceWaiter = null;
        }

        _ = waiter?.TrySetResult();
    }

    private void OnTransmit(byte value) => OutputByte?.Invoke(value);
}
