using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Devices.Console;

/// <summary>Dwurejestrowy, tekstowy port wejścia/wyjścia dla maszyn emulowanych.</summary>
public sealed class ConsolePort : IMemoryMapped, IPortMapped, IConsoleEndpoint
{
    public const int InputCapacity = 256;
    private readonly object _gate=new();
    private readonly Queue<byte> _input=new();
    private TaskCompletionSource? _spaceWaiter;
    private volatile int _pending; // mirrors _input.Count so the per-instruction poll needs no lock

    /// <summary>True when a byte waits in the input queue; lock-free, for hot-path polling.</summary>
    public bool HasInput=>_pending!=0;

    public string Name=>"ConsolePort";
    public event Action<byte>? OutputByte;

    public bool TryEnqueueInput(byte value)
    {
        lock(_gate)
        {
            if(_input.Count==InputCapacity)return false;
            _input.Enqueue(value);
            _pending=_input.Count;
            return true;
        }
    }

    public ValueTask WaitForInputSpaceAsync(CancellationToken cancellationToken=default)
    {
        lock(_gate)
        {
            if(_input.Count<InputCapacity)return ValueTask.CompletedTask;
            _spaceWaiter??=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            return new ValueTask(_spaceWaiter.Task.WaitAsync(cancellationToken));
        }
    }

    public byte Read(uint offset)=>offset switch{0=>ReadInput(),1=>GetStatus(),_=>0xFF};
    public void Write(uint offset,byte value){if(offset==0)OutputByte?.Invoke(value);}
    public byte In(ushort port)=>port switch{0=>ReadInput(),1=>GetStatus(),_=>0xFF};
    public void Out(ushort port,byte value){if(port==0)OutputByte?.Invoke(value);}
    public void Reset()
    {
        TaskCompletionSource? waiter;
        lock(_gate){_input.Clear();_pending=0;waiter=_spaceWaiter;_spaceWaiter=null;}
        waiter?.TrySetResult();
    }
    public void Advance(long cycles){}

    private byte ReadInput()
    {
        TaskCompletionSource? waiter=null;
        byte value;
        lock(_gate)
        {
            if(_input.Count==0)return 0;
            value=_input.Dequeue();
            _pending=_input.Count;
            if(_spaceWaiter is not null){waiter=_spaceWaiter;_spaceWaiter=null;}
        }
        waiter?.TrySetResult();
        return value;
    }

    private byte GetStatus(){lock(_gate)return (byte)((_input.Count==0?0:0x01)|0x80);}
}
