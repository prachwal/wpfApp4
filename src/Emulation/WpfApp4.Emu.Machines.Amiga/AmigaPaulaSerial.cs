using System.Numerics;
using WpfApp4.Emu.Abstractions.Serial;

namespace WpfApp4.Emu.Machines.Amiga;

public sealed record AmigaPaulaSerialSnapshot(ushort Period, ushort ReceiveData, ushort TransmitData, ushort TransmitShift, bool ReceiveFull,
    bool Overrun, bool TransmitEmpty, bool ShiftEmpty, int TransmitCyclesLeft, int ReceiveCyclesLeft, ushort ReceiveShift,
    ushort[] PendingReceive, int ReceiveRead, int ReceiveWrite, int ReceiveCount, bool ReceiveNineBit, bool? TransmitNineBit = null,
    bool BreakEnabled = false, bool ReceiveLineLow = false);

/// <summary>OCS Paula serial shifter, clocked in CPU cycles from SERPER.</summary>
public sealed class AmigaPaulaSerial : ISerialMachinePort
{
    private const int CpuCyclesPerColorClock = 2;
    private const int ReceiveCapacity = 256;
    private const ushort QueueFramingErrorBit = 0x8000;
    private readonly ushort[] _receiveQueue = new ushort[ReceiveCapacity];
    private Action<int, bool>? _interrupt;
    private int _receiveRead, _receiveWrite, _receiveCount;
    private ushort _period;
    private ushort _receiveData;
    private ushort _transmitHolding, _transmitShift;
    private bool _receiveFull, _overrun, _transmitEmpty = true, _shiftEmpty = true;
    private int _transmitCyclesLeft, _receiveCyclesLeft;
    private ushort _receiveShift;
    private bool _receiveNineBit;
    private bool _transmitNineBit;
    private SerialLineSettings _farSettings = SerialLineSettings.Default;
    private SerialDeviceLines? _deviceLines;
    private bool _breakEnabled;
    private bool _receiveLineLow;

    public bool NeedsAdvance => !_transmitEmpty || !_shiftEmpty || _transmitCyclesLeft != 0 || _receiveCyclesLeft != 0 || _receiveCount != 0;
    public SerialLineSettings FarSettings { get => _farSettings; set => _farSettings = value; }
    public bool HonorRts { get; set; }
    public bool WirePlug { get; set; }
    public bool TransmitLineLow => _breakEnabled;
    public bool ReceiveLineLow { get => _receiveLineLow; set => _receiveLineLow = value; }
    public SerialDeviceLines? DeviceLines => _deviceLines;
    public SerialControlLines ComputerLines { get; private set; }
    public event Action<SerialByte>? FarReceived;
    public event Action<ushort>? FrameTransmitted;
    public Action? DeviceLinesChanged { get; set; }

    public void AttachInterrupt(Action<int, bool> interrupt) => _interrupt = interrupt ?? throw new ArgumentNullException(nameof(interrupt));

    public ushort ReadDataRegister()
    {
        bool rxdHigh = !(_receiveLineLow || (WirePlug && _breakEnabled));
        ushort value = (ushort)(_receiveData | (_overrun ? 0x8000 : 0) | (_receiveFull ? 0x4000 : 0)
            | (_transmitEmpty ? 0x2000 : 0) | (_shiftEmpty ? 0x1000 : 0) | (rxdHigh ? 0x0800 : 0));
        return value;
    }

    public void AcknowledgeReceive()
    {
        _receiveFull = false;
        _overrun = false;
        _interrupt?.Invoke(11, false);
    }

    public void WritePeriod(ushort value) => _period = value;

    public void WriteData(ushort value)
    {
        if (value == 0 || !_transmitEmpty) return;
        _transmitHolding = value;
        _transmitEmpty = false;
        _interrupt?.Invoke(0, false);
        StartTransmitIfReady();
    }

    public void Advance(long cycles)
    {
        if (cycles <= 0 || (_transmitCyclesLeft == 0 && _receiveCyclesLeft == 0 && _receiveCount == 0)) return;
        long remaining = cycles;
        while (remaining > 0)
        {
            if (_receiveCyclesLeft == 0 && _receiveCount > 0)
            {
                _receiveShift = _receiveQueue[_receiveRead];
                _receiveRead = (_receiveRead + 1) % ReceiveCapacity;
                _receiveCount--;
                _receiveNineBit = (_period & 0x8000) != 0;
                _receiveCyclesLeft = CharacterCycles;
            }
            int next = Math.Min(PositiveOrMaximum(_transmitCyclesLeft), PositiveOrMaximum(_receiveCyclesLeft));
            if (next == int.MaxValue)
                break;
            int elapsed = (int)Math.Min(remaining, next);
            remaining -= elapsed;
            if (_transmitCyclesLeft > 0) _transmitCyclesLeft -= elapsed;
            bool receiveWasActive = _receiveCyclesLeft > 0;
            if (receiveWasActive) _receiveCyclesLeft -= elapsed;
            if (_transmitCyclesLeft == 0 && !_shiftEmpty)
            {
                _shiftEmpty = true;
                int dataBits = _transmitNineBit ? 9 : 8;
                ushort mask = _transmitNineBit ? (ushort)0x01FF : (ushort)0x00FF;
                if (!_breakEnabled)
                {
                    ushort frame = (ushort)(_transmitShift & mask);
                    bool framingError = (_transmitShift >> dataBits) != 0 && ((_transmitShift >> dataBits) & 1) == 0;
                    FrameTransmitted?.Invoke(frame);
                    bool parityError = _transmitNineBit && _farSettings.DataBits == 8 && _farSettings.Parity != SerialParity.None
                        && HasNineBitParityError(frame, _farSettings.Parity);
                    FarReceived?.Invoke(new SerialByte((byte)frame, framingError, parityError));
                    if (WirePlug) _ = TrySendToComputer(frame, framingError);
                }
                StartTransmitIfReady();
            }
            if (receiveWasActive && _receiveCyclesLeft == 0)
            {
                CompleteReceive();
            }
        }
    }

    public bool TrySendToComputer(byte value) => TrySendToComputer((ushort)value, framingError: false);

    public bool TrySendToComputer(ushort value) => TrySendToComputer(value, framingError: false);

    public bool TrySendToComputer(ushort value, bool framingError)
    {
        ushort encoded = (ushort)((value & 0x01FF) | (framingError ? QueueFramingErrorBit : 0));
        if (_receiveCount == ReceiveCapacity) return false;
        _receiveQueue[_receiveWrite] = encoded;
        _receiveWrite = (_receiveWrite + 1) % ReceiveCapacity;
        _receiveCount++;
        return true;
    }

    public void DiscardPending() { _receiveRead = _receiveWrite = _receiveCount = 0; }

    public void SetDeviceLines(SerialDeviceLines? lines) { _deviceLines = lines; DeviceLinesChanged?.Invoke(); }

    public void SetBreakEnabled(bool enabled) => _breakEnabled = enabled;

    public void SetReceiveLineLow(bool low) => _receiveLineLow = low;

    public void SetControlLines(bool dtr, bool rts) => ComputerLines = new SerialControlLines(dtr, rts);

    public void Reset()
    {
        _period = 0;
        _receiveData = _transmitHolding = _transmitShift = 0;
        _receiveFull = _overrun = false;
        _transmitEmpty = _shiftEmpty = true;
        _transmitCyclesLeft = _receiveCyclesLeft = 0;
        _receiveShift = 0;
        _receiveNineBit = false;
        _transmitNineBit = false;
        _breakEnabled = false;
        _receiveLineLow = false;
        DiscardPending();
        ComputerLines = default;
        _deviceLines = null;
    }

    public AmigaPaulaSerialSnapshot Capture() => new(_period, _receiveData, _transmitHolding, _transmitShift, _receiveFull, _overrun,
        _transmitEmpty, _shiftEmpty, _transmitCyclesLeft, _receiveCyclesLeft, _receiveShift,
        (ushort[])_receiveQueue.Clone(), _receiveRead, _receiveWrite, _receiveCount, _receiveNineBit, _transmitNineBit, _breakEnabled, _receiveLineLow);

    public void Restore(AmigaPaulaSerialSnapshot state)
    {
        _period = state.Period; _receiveData = state.ReceiveData; _transmitHolding = state.TransmitData; _transmitShift = state.TransmitShift;
        _receiveFull = state.ReceiveFull; _overrun = state.Overrun; _transmitEmpty = state.TransmitEmpty;
        _shiftEmpty = state.ShiftEmpty; _transmitCyclesLeft = state.TransmitCyclesLeft;
        _receiveCyclesLeft = state.ReceiveCyclesLeft; _receiveShift = state.ReceiveShift; _receiveNineBit = state.ReceiveNineBit;
        _transmitNineBit = state.TransmitNineBit ?? (_period & 0x8000) != 0;
        _breakEnabled = state.BreakEnabled;
        _receiveLineLow = state.ReceiveLineLow;
        _receiveRead = Math.Clamp(state.ReceiveRead, 0, ReceiveCapacity - 1);
        _receiveWrite = Math.Clamp(state.ReceiveWrite, 0, ReceiveCapacity - 1);
        _receiveCount = Math.Clamp(state.ReceiveCount, 0, ReceiveCapacity);
        Array.Copy(state.PendingReceive, _receiveQueue, Math.Min(state.PendingReceive.Length, _receiveQueue.Length));
    }

    private int CharacterCycles => (int)Math.Min(int.MaxValue, ((long)(_period & 0x7FFF) + 1)
        * CpuCyclesPerColorClock * ((_period & 0x8000) != 0 ? 11 : 10));

    private int ComputeTransmitCycles(ushort shiftWord, bool nineBit)
    {
        int dataBits = nineBit ? 9 : 8;
        int upper = shiftWord >> dataBits;
        int totalBits = upper == 0
            ? 1 + dataBits + 1
            : 1 + (32 - BitOperations.LeadingZeroCount((uint)shiftWord));
        return (int)Math.Min(int.MaxValue, ((long)(_period & 0x7FFF) + 1) * CpuCyclesPerColorClock * totalBits);
    }

    private static int PositiveOrMaximum(int value) => value > 0 ? value : int.MaxValue;

    private void StartTransmitIfReady()
    {
        if (!_transmitEmpty && _shiftEmpty)
        {
            _transmitShift = _transmitHolding;
            _transmitNineBit = (_period & 0x8000) != 0;
            _shiftEmpty = false;
            _transmitEmpty = true;
            _transmitCyclesLeft = ComputeTransmitCycles(_transmitShift, _transmitNineBit);
            _interrupt?.Invoke(0, true);
        }
    }

    private static bool HasNineBitParityError(ushort frame, SerialParity parity)
    {
        bool receivedParity = (frame & 0x0100) != 0;
        bool expectedParity = parity switch
        {
            SerialParity.Even => (BitOperations.PopCount((uint)(byte)frame) & 1) == 1,
            SerialParity.Odd => (BitOperations.PopCount((uint)(byte)frame) & 1) == 0,
            SerialParity.Mark => true,
            SerialParity.Space => false,
            _ => receivedParity,
        };
        return receivedParity != expectedParity;
    }

    private void CompleteReceive()
    {
        if (_receiveFull)
        {
            _overrun = true;
        }
        else
        {
            bool framingError = (_receiveShift & QueueFramingErrorBit) != 0;
            ushort dataMask = _receiveNineBit ? (ushort)0x01FF : (ushort)0x00FF;
            ushort stopBit = framingError ? (ushort)0 : (_receiveNineBit ? (ushort)0x0200 : (ushort)0x0100);
            _receiveData = (ushort)((_receiveShift & dataMask) | stopBit);
        }
        _receiveFull = true;
        _interrupt?.Invoke(11, true);
    }
}
