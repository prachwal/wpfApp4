namespace WpfApp4.Emu.Machines.BbcMicro;

public sealed partial class BbcMicroBus
{
    private long _cassetteShiftRemaining;
    private long _cassetteHoldingDuration;
    private long _cassetteReadyDelay;

    public BbcCassetteUefRecorder UefRecorder { get; } = new();
    private bool CassetteTxReady => (_serialUla & 0x40) != 0 ||
        (_cassetteReadyDelay == 0 && _cassetteHoldingDuration == 0);
    private bool CassetteTxIrq => (_serialUla & 0x40) == 0 &&
        (_acia.Control & 0x60) == 0x20 && CassetteTxReady;

    private void ResetCassetteTiming()
    {
        _cassetteShiftRemaining = _cassetteHoldingDuration = 0;
        _cassetteReadyDelay = 0;
    }

    private void OnAciaTransmit(byte value)
    {
        if ((_serialUla & 0x40) != 0)
        {
            SerialTransmitted?.Invoke(value);
            return;
        }

        byte control = _acia.Control;
        int format = (control >> 2) & 7;
        int bits = 1 + (format < 4 ? 7 : 8) + (format < 4 || format >= 6 ? 1 : 0)
            + (format is 0 or 1 or 4 ? 2 : 1);
        int divider = (control & 3) switch { 0 => 1, 1 => 16, 2 => 64, _ => 16 };
        // The cassette clock is 19.2 kHz at the ACIA input.
        long duration = ((long)ClockHz * bits * divider + 19_200 - 1) / 19_200;
        long delay = _cassetteShiftRemaining + _cassetteHoldingDuration;
        if (TapeRecorder.IsRecording && UefRecorder.IsRecording && (_serialUla & 0x80) != 0)
            UefRecorder.Transmit(value, control, delay, duration);
        if (TapeRecorder.IsRecording && (_serialUla & 0x80) != 0)
            _cassetteTransmitter.Enqueue(value, control);

        if (_cassetteShiftRemaining == 0)
        {
            _cassetteShiftRemaining = duration;
            _cassetteReadyDelay = ((long)ClockHz * divider + 19_200 - 1) / 19_200;
        }
        else _cassetteHoldingDuration = duration;
    }

    private void AdvanceCassetteTiming(long cycles)
    {
        _cassetteReadyDelay = Math.Max(0, _cassetteReadyDelay - cycles);
        if (cycles < _cassetteShiftRemaining)
        {
            _cassetteShiftRemaining -= cycles;
            return;
        }
        cycles -= _cassetteShiftRemaining;
        _cassetteShiftRemaining = _cassetteHoldingDuration;
        _cassetteHoldingDuration = 0;
        _cassetteShiftRemaining = Math.Max(0, _cassetteShiftRemaining - cycles);
    }
}
