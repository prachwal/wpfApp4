using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Console;
using WpfApp4.Emu.Devices.Z80Sio;

namespace WpfApp4.Emu.Machines.Kaypro;

/// <summary>
/// Kaypro II / 4 serial ASCII keyboard endpoint delivering queued keystrokes to Z80 SIO channel B.
/// </summary>
public sealed class KayproKeyboard(Z80Sio sio) : IDevice, IConsoleEndpoint
{
    private const int Capacity = 256;

    private readonly Lock _gate = new();
    private readonly Queue<byte> _pending = new();
    private readonly Z80Sio _sio = sio ?? throw new ArgumentNullException(nameof(sio));
    private TaskCompletionSource? _spaceWaiter;

    public string Name => "Kaypro II keyboard";

    public event Action<byte>? OutputByte
    {
        add { }
        remove { }
    }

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

    /// <summary>Queues the whole text or nothing: false when it does not fit.</summary>
    public bool TypeAscii(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return true;
        }

        lock (_gate)
        {
            if (text.Count(static ch => ch <= 0x7F) > Capacity - _pending.Count)
            {
                return false;
            }

            foreach (char ch in text)
            {
                if (ch <= 0x7F)
                {
                    _pending.Enqueue((byte)ch);
                }
            }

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

            if (!_sio.CanReceive(1) || !_sio.TryReceive(value))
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
}
