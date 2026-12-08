using System.Runtime.CompilerServices;

namespace WpfApp4.Emu.Machines.AtariSt;

/// <summary>Motorola MC6850 ACIA register, status/control, and receive-FIFO logic shared by Atari ST IKBD and MIDI ports.</summary>
public sealed class Mc6850Acia
{
    public const byte StatusRdrf = 0x01;
    public const byte StatusTdre = 0x02;
    public const byte StatusIrq = 0x80;
    public const byte ControlMasterResetMask = 0x03;
    public const byte ControlRxIrqEnable = 0x80;

    private readonly byte[] _receive;
    private readonly int _receiveMask;
    private readonly byte _defaultReceiveData;
    private readonly Action<byte>? _onTransmit;
    private readonly Action? _onStateChanged;
    private int _receiveHead;
    private int _receiveCount;
    private byte _control;
    private byte _receiveData;
    private byte _lastTransmitted;

    public Mc6850Acia(int receiveCapacity = 128, byte defaultReceiveData = 0, Action<byte>? onTransmit = null, Action? onStateChanged = null)
    {
        if (receiveCapacity <= 0 || (receiveCapacity & (receiveCapacity - 1)) != 0)
            throw new ArgumentOutOfRangeException(nameof(receiveCapacity), "Receive capacity must be a positive power of two.");
        _receive = new byte[receiveCapacity];
        _receiveMask = receiveCapacity - 1;
        _defaultReceiveData = defaultReceiveData;
        _receiveData = defaultReceiveData;
        _onTransmit = onTransmit;
        _onStateChanged = onStateChanged;
    }

    public int ReceiveCapacity => _receive.Length;
    public int ReceiveCount => _receiveCount;
    public byte Control => _control;
    public byte ReceiveData => _receiveData;
    public byte LastTransmitted => _lastTransmitted;
    public bool HasReceiveData => _receiveCount != 0;
    public bool RxIrqEnabled => (_control & ControlRxIrqEnable) != 0;
    public bool IrqActive => RxIrqEnabled && _receiveCount != 0;
    public byte Status
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => (byte)(StatusTdre | (_receiveCount == 0 ? 0 : StatusRdrf) | (IrqActive ? StatusIrq : 0));
    }

    public byte Read(int register)
    {
        if ((register & 1) == 0) return Status;
        if (TryDequeue(out byte value))
        {
            _receiveData = value;
            _onStateChanged?.Invoke();
        }
        return _receiveData;
    }

    public void Write(int register, byte value)
    {
        if ((register & 1) == 0)
        {
            _control = value;
            if ((value & ControlMasterResetMask) == ControlMasterResetMask) ResetInternal();
            _onStateChanged?.Invoke();
            return;
        }
        _lastTransmitted = value;
        _onTransmit?.Invoke(value);
    }

    public bool TryEnqueue(byte value)
    {
        if (!EnqueueByte(value)) return false;
        _onStateChanged?.Invoke();
        return true;
    }

    public void Enqueue(byte value) => TryEnqueue(value);

    public bool TryEnqueue(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty || _receiveCount > _receive.Length - bytes.Length) return false;
        for (int i = 0; i < bytes.Length; i++) EnqueueByte(bytes[i]);
        _onStateChanged?.Invoke();
        return true;
    }

    public void Reset()
    {
        ResetInternal();
        _onStateChanged?.Invoke();
    }

    public byte[] CaptureReceiveQueue()
    {
        var receive = new byte[_receiveCount];
        for (int i = 0; i < _receiveCount; i++)
            receive[i] = _receive[(_receiveHead + i) & _receiveMask];
        return receive;
    }

    public void RestoreState(byte control, byte lastTransmitted, byte receiveData, ReadOnlySpan<byte> receiveQueue)
    {
        _receiveHead = 0;
        _receiveCount = 0;
        foreach (byte value in receiveQueue) EnqueueByte(value);
        _control = control;
        _lastTransmitted = lastTransmitted;
        _receiveData = receiveData;
        _onStateChanged?.Invoke();
    }

    private void ResetInternal()
    {
        _receiveHead = 0;
        _receiveCount = 0;
        _control = 0;
        _receiveData = _defaultReceiveData;
        _lastTransmitted = 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool EnqueueByte(byte value)
    {
        if (_receiveCount >= _receive.Length) return false;
        _receive[(_receiveHead + _receiveCount) & _receiveMask] = value;
        _receiveCount++;
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryDequeue(out byte value)
    {
        if (_receiveCount == 0) { value = 0; return false; }
        value = _receive[_receiveHead];
        _receiveHead = (_receiveHead + 1) & _receiveMask;
        _receiveCount--;
        return true;
    }
}
