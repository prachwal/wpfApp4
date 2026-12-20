namespace WpfApp4.Emu.Machines.Einstein;

public sealed partial class EinsteinBus
{
    private readonly EinsteinSerial _serial = new();
    public event Action<byte>? PrinterByte;
    public Func<bool>? PrinterReady { get; set; }
    public void SetUserPortInput(byte value) => Pio.PortBInput = value;
    public void StrobeUserPort()
    {
        Pio.SetStrobe(1, true);
        Pio.SetStrobe(1, false);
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
        if (_serial.InterruptVector is { } vector && SetInterruptVector is { } setVector) setVector(vector);
        else _cpu?.SetIrq(false);
    }
    public void AcknowledgeSerialInterrupt() { _serial.Acknowledge(); UpdateSerialInterrupt(); }
    private byte ReadUsart(bool control) => control ? _serial.ReadStatus() : _serial.ReadData();
    private void WriteUsart(bool control, byte value)
    {
        if (control) _serial.WriteControl(value); else _serial.WriteData(value);
    }
    private byte ReadCtc(int ch) => _serial.ReadCtc(ch);
    private void WriteCtc(int ch, byte value) { _serial.WriteCtc(ch, value); UpdateSerialInterrupt(); }
}
