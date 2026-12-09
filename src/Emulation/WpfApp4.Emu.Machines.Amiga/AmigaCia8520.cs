using WpfApp4.Emu.Devices.Cia6526;

namespace WpfApp4.Emu.Machines.Amiga;

public sealed record AmigaCia8520Snapshot(byte Pra, byte Prb, byte Ddra, byte Ddrb,
    ushort TimerALatch, ushort TimerBLatch, ushort TimerA, ushort TimerB, uint Tod, uint Alarm,
    uint TodReadLatch, bool TodLatched, byte Shift, byte IcrFlags, byte IcrMask, byte Cra, byte Crb, byte InputA, byte InputB,
    bool TodStopped = false, Cia6526SerialState? Serial = null);

/// <summary>
/// The shared <see cref="Cia6526"/> in its 8520 variant, wired the Amiga way: timers get E-clock ticks, TOD gets a
/// sync pulse, and a change of the interrupt line is pushed to Paula.
/// </summary>
public sealed class AmigaCia8520
{
    private readonly Cia6526 _chip = new() { Is8520 = true };
    private bool _irq;
    private bool _overlay = true; // port A bit 0, cached: the bus asks on every low-memory access

    public Action<bool>? IrqChanged { get; set; }
    /// <summary>The serial port left output mode: how the computer acknowledges a key.</summary>
    public Action? SerialOutputEnded { get; set; }
    /// <summary>The port B pin levels after a write to PRB or DDRB, a timer's toggle or a reset (the disk drive lines on CIA-B).</summary>
    public Action<byte>? PortBPinsChanged { get; set; }
    public Action<byte>? PortAPinsChanged { get; set; }
    public bool OverlayEnabled => _overlay;
    public bool IrqAsserted => _chip.Irq;

    public AmigaCia8520() => _chip.PortBOutput += OnPortBOutput;

    /// <summary>Port B pin levels: outputs from PRB where DDRB is set, the input latch elsewhere.</summary>
    // ponytail: timer outputs on PB6/PB7 are not folded in; the disk lines are plain port bits.
    public byte PortBPins => (byte)((_chip.Peek(1) & _chip.Peek(3)) | (_chip.PortBInput & ~_chip.Peek(3)));
    public byte PortAPins => _chip.PortALevels;

    public byte ReadRegister(int register)
    {
        byte value = _chip.Read((uint)register);
        if ((register & 0xF) == 13) UpdateIrq();
        return value;
    }

    public void WriteRegister(int register, byte value)
    {
        if ((register & 0xF) == 14 && (_chip.Peek(14) & ~value & 0x40) != 0) SerialOutputEnded?.Invoke();
        _chip.Write((uint)register, value);
        if ((register & 0xD) == 0) UpdateOverlay(); // PRA or DDRA
        if ((register & 0xD) == 0) PortAPinsChanged?.Invoke(PortAPins);
        UpdateIrq();
    }

    // perf-reviewed 2026-12-08: batched in the chip, no allocation; most calls carry zero ticks and leave early.
    public void AdvanceEClock(int ticks)
    {
        if (ticks <= 0) return;
        _chip.Advance(ticks);
        UpdateIrq();
    }

    public void ClockTod()
    {
        _chip.AdvanceTodPulses(1);
        UpdateIrq();
    }

    /// <summary>The FLAG pin: the disk index on CIA-B, the printer's acknowledge on CIA-A.</summary>
    public void SetFlag(bool high) { _chip.SetFlag(high); UpdateIrq(); }

    /// <summary>A byte clocked in by the device on SP and CNT, most significant bit first.</summary>
    public void ReceiveSerial(byte value)
    {
        for (int bit = 7; bit >= 0; bit--) ReceiveSerialBit(((value >> bit) & 1) != 0);
    }

    /// <summary>One CNT pulse with SP at the given level.</summary>
    public void ReceiveSerialBit(bool high)
    {
        _chip.SetSerialPin(high);
        _chip.SetCnt(true);
        _chip.SetCnt(false);
        UpdateIrq();
    }

    public void SetInputs(byte portA, byte portB) { _chip.PortAInput = portA; _chip.PortBInput = portB; UpdateOverlay(); }

    public AmigaCia8520Snapshot Capture()
    {
        Cia6526State s = _chip.Capture();
        return new(s.Pra, s.Prb, s.Ddra, s.Ddrb, s.TimerALatch, s.TimerBLatch, s.TimerA, s.TimerB, s.Tod, s.Alarm,
            s.TodReadLatch, s.TodLatched, s.Sdr, s.InterruptFlags, s.InterruptMask, s.Cra, s.Crb,
            _chip.PortAInput, _chip.PortBInput, s.TodStopped, s.Serial);
    }

    public void Restore(AmigaCia8520Snapshot s)
    {
        _chip.Restore(new Cia6526State(s.Pra, s.Prb, s.Ddra, s.Ddrb, s.Shift, s.Cra, s.Crb, s.TimerA, s.TimerALatch,
            s.TimerB, s.TimerBLatch, s.IcrFlags, s.IcrMask, s.Tod, s.Alarm, s.TodReadLatch, s.TodLatched, s.TodStopped, s.Serial));
        SetInputs(s.InputA, s.InputB);
        UpdateIrq();
        PortAPinsChanged?.Invoke(PortAPins);
    }

    // The input pins belong to the outside world (mouse, drives), so a reset leaves them as they are.
    public void Reset()
    {
        _chip.Reset();
        _chip.SetFlag(true); // the FLAG pin idles high, so the next index pulse is a falling edge
        UpdateOverlay();
        UpdateIrq();
        PortBPinsChanged?.Invoke(PortBPins);
        PortAPinsChanged?.Invoke(PortAPins);
    }

    private void OnPortBOutput(byte _) => PortBPinsChanged?.Invoke(PortBPins);

    private void UpdateOverlay() => _overlay = (_chip.PortALevels & 1) != 0;

    private void UpdateIrq()
    {
        bool irq = _chip.Irq;
        if (irq == _irq) return;
        _irq = irq;
        IrqChanged?.Invoke(irq);
    }
}
