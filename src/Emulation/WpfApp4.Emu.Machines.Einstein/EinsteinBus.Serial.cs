namespace WpfApp4.Emu.Machines.Einstein;

public sealed partial class EinsteinBus
{
    private readonly EinsteinSerial _serial = new();
    public event Action<byte>? PrinterByte;
    public Func<bool>? PrinterReady { get; set; }
    public bool HasUserPort => !_extended256k;
    public byte UserPortInput => Pio.PortBInput;
    public bool UserPortReady => Pio.IsReady(1);
    public byte UserPortOutputValue => Pio.OutputLatch(1);
    public byte UserPortOutputMask => Pio.OutputMask(1);
    public void SetUserPortInput(byte value)
    {
        if (!HasUserPort) return;
        Pio.PortBInput = value;
        UpdateSerialInterrupt();
    }
    public void StrobeUserPort()
    {
        if (!HasUserPort) return;
        Pio.SetStrobe(1, true);
        Pio.SetStrobe(1, false);
        UpdateSerialInterrupt();
    }
    public event Action<byte>? UserPortOutput
    {
        add => Pio.PortBOutput += value;
        remove => Pio.PortBOutput -= value;
    }
    private void PrintByte(byte value)
    {
        if (PrinterReady?.Invoke() != true) return;
        PrinterByte?.Invoke(value);
        Pio.SetStrobe(0, true); Pio.SetStrobe(0, false);
    }
    public Action<byte>? SetInterruptVector { get; set; }
    public event Action<byte>? SerialTransmitted
    {
        add => _serial.Transmitted += value;
        remove => _serial.Transmitted -= value;
    }
    public bool ReceiveSerial(byte value) => _serial.TryReceive(value);
    private void ResetSerial() => _serial.Reset();
    private void AdvanceSerial(long cycles)
    {
        _serial.Advance(cycles);
        UpdateSerialInterrupt();
    }
    private void UpdateSerialInterrupt()
    {
        byte? vector = _keyboardPending ? (byte)0xf7 : _serial.InterruptVector ?? (!_extended256k ? Pio.PendingInterruptVector : null);
        if (vector is { } pending && SetInterruptVector is { } setVector) setVector(pending);
        else _cpu?.SetIrq(false);
    }
    public void AcknowledgeSerialInterrupt()
    {
        if (_keyboardPending) { } // Cleared by reading the keyboard status port.
        else if (_serial.InterruptVector is not null) _serial.Acknowledge();
        else if (!_extended256k) Pio.TryAcknowledgeInterrupt(out _);
        // Keep the acknowledged vector on the data bus throughout the INTA cycle.
        _cpu?.SetIrq(false);
    }
    private byte ReadUsart(bool control) => control ? _serial.ReadStatus() : _serial.ReadData();
    private void WriteUsart(bool control, byte value)
    {
        if (control) _serial.WriteControl(value); else _serial.WriteData(value);
    }
    private byte ReadCtc(int ch) => _serial.ReadCtc(ch);
    private void WriteCtc(int ch, byte value) { _serial.WriteCtc(ch, value); UpdateSerialInterrupt(); }
}
