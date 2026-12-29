using WpfApp4.Emu.Devices.Cia;

namespace WpfApp4.Emu.Machines.Amiga;

public sealed record AmigaCia8520Snapshot(byte Pra, byte Prb, byte Ddra, byte Ddrb,
    ushort TimerALatch, ushort TimerBLatch, ushort TimerA, ushort TimerB, uint Tod, uint Alarm,
    uint TodReadLatch, bool TodLatched, byte Shift, byte IcrFlags, byte IcrMask, byte Cra, byte Crb, byte InputA, byte InputB,
    bool TodStopped = false, Cia6526State? Chip = null);

/// <summary>
/// The shared <see cref="Cia6526"/> in its 8520 variant, wired the Amiga way: timers get E-clock ticks, TOD gets a
/// sync pulse, and a change of the interrupt line is pushed to Paula.
/// </summary>
public sealed class AmigaCia8520
{
    private readonly Cia6526 _chip = new() { Is8520 = true, Revision = Cia6526Revision.Mos6526A };
    private bool _irq;
    private bool _overlay = true; // port A bit 0, cached: the bus asks on every low-memory access

    public Action<bool>? IrqChanged { get; set; }
    /// <summary>The serial port left output mode: how the computer acknowledges a key.</summary>
    public Action? SerialOutputEnded { get; set; }
    /// <summary>The port B pin levels after a write to PRB or DDRB, a timer's toggle or a reset (the disk drive lines on CIA-B).</summary>
    public Action<byte>? PortBPinsChanged { get; set; }
    public Action<byte>? PortAPinsChanged { get; set; }
    public bool OverlayEnabled => _overlay;
    public bool IrqAsserted => _chip.IrqAsserted;

    public AmigaCia8520() => _chip.PortBPinsChanged += OnPortBOutput;

    /// <summary>Port B pin levels: outputs from PRB where DDRB is set, the input latch elsewhere.</summary>
    // ponytail: timer outputs on PB6/PB7 are not folded in; the disk lines are plain port bits.
    public byte PortBPins => _chip.PortBLevels;
    public byte PortAPins => _chip.PortALevels;
    public byte DataDirectionB => _chip.DataDirectionB;

    public byte ReadRegister(int register)
    {
        byte value = _chip.Read((ushort)(register & 0xF));
        if ((register & 0xF) == 13) UpdateIrq();
        return value;
    }

    public void WriteRegister(int register, byte value)
    {
        if ((register & 0xF) == 14 && (_chip.ControlA & ~value & 0x40) != 0) SerialOutputEnded?.Invoke();
        _chip.Write((ushort)(register & 0xF), value);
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
    public void SetFlag(bool high) { _chip.SetFlagPin(high); UpdateIrq(); }

    /// <summary>A byte clocked in by the device on SP and CNT, most significant bit first.</summary>
    public void ReceiveSerial(byte value)
    {
        for (int bit = 7; bit >= 0; bit--) ReceiveSerialBit(((value >> bit) & 1) != 0);
    }

    /// <summary>One CNT pulse with SP at the given level.</summary>
    public void ReceiveSerialBit(bool high)
    {
        _chip.SetSerialPin(high);
        _chip.SetCntPin(false); // a clean rising edge whatever level CNT idled at
        _chip.SetCntPin(true);
        _chip.SetCntPin(false);
        UpdateIrq();
    }

    public void SetInputs(byte portA, byte portB) { _chip.PortAInput = portA; _chip.PortBInput = portB; UpdateOverlay(); }

    public AmigaCia8520Snapshot Capture()
    {
        Cia6526State s = _chip.CaptureState();
        return new(s.PortA, s.PortB, s.DataDirectionA, s.DataDirectionB, s.TimerALatch, s.TimerBLatch, s.TimerACounter,
            s.TimerBCounter, Pack(s.TimeOfDayTenths, s.TimeOfDaySeconds, s.TimeOfDayMinutes, s.TimeOfDayHours),
            Pack(s.TimeOfDayAlarmTenths, s.TimeOfDayAlarmSeconds, s.TimeOfDayAlarmMinutes, s.TimeOfDayAlarmHours),
            Pack(s.TimeOfDayLatchTenths, s.TimeOfDayLatchSeconds, s.TimeOfDayLatchMinutes, s.TimeOfDayLatchHours),
            s.TimeOfDayLatched, s.SerialData, s.InterruptLatch, s.InterruptMask, s.ControlA, s.ControlB,
            _chip.PortAInput, _chip.PortBInput, s.TimeOfDayStopped, s);
    }

    public void Restore(AmigaCia8520Snapshot s)
    {
        // The wiring state (pin levels, serial shifter, timer outputs) comes from the full chip state when the snapshot has it.
        Cia6526State full = s.Chip ?? _chip.CaptureState();
        _chip.RestoreState(full with
        {
            PortA = s.Pra, PortB = s.Prb, DataDirectionA = s.Ddra, DataDirectionB = s.Ddrb,
            TimerACounter = s.TimerA, TimerALatch = s.TimerALatch, TimerBCounter = s.TimerB, TimerBLatch = s.TimerBLatch,
            TimeOfDayTenths = (byte)s.Tod, TimeOfDaySeconds = (byte)(s.Tod >> 8), TimeOfDayMinutes = (byte)(s.Tod >> 16), TimeOfDayHours = (byte)(s.Tod >> 24),
            TimeOfDayAlarmTenths = (byte)s.Alarm, TimeOfDayAlarmSeconds = (byte)(s.Alarm >> 8), TimeOfDayAlarmMinutes = (byte)(s.Alarm >> 16), TimeOfDayAlarmHours = (byte)(s.Alarm >> 24),
            TimeOfDayLatchTenths = (byte)s.TodReadLatch, TimeOfDayLatchSeconds = (byte)(s.TodReadLatch >> 8), TimeOfDayLatchMinutes = (byte)(s.TodReadLatch >> 16), TimeOfDayLatchHours = (byte)(s.TodReadLatch >> 24),
            TimeOfDayLatched = s.TodLatched, TimeOfDayStopped = s.TodStopped, SerialData = s.Shift,
            InterruptLatch = s.IcrFlags, InterruptMask = s.IcrMask, ControlA = s.Cra, ControlB = s.Crb,
            TimeOfDayExternallyClocked = true,
        });
        SetInputs(s.InputA, s.InputB);
        UpdateIrq();
        PortAPinsChanged?.Invoke(PortAPins);
    }

    private static uint Pack(byte b0, byte b1, byte b2, byte b3) => (uint)(b0 | (b1 << 8) | (b2 << 16) | (b3 << 24));

    // The input pins belong to the outside world (mouse, drives), so a reset leaves them as they are.
    public void Reset()
    {
        _chip.Reset();
        _chip.SetFlagPin(true); // the FLAG pin idles high, so the next index pulse is a falling edge
        UpdateOverlay();
        UpdateIrq();
        PortBPinsChanged?.Invoke(PortBPins);
        PortAPinsChanged?.Invoke(PortAPins);
    }

    private void OnPortBOutput(byte _) => PortBPinsChanged?.Invoke(PortBPins);

    private void UpdateOverlay() => _overlay = (_chip.PortALevels & 1) != 0;

    private void UpdateIrq()
    {
        bool irq = _chip.IrqAsserted;
        if (irq == _irq) return;
        _irq = irq;
        IrqChanged?.Invoke(irq);
    }
}
