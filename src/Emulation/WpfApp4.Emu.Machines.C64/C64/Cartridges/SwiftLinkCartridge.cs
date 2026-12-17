using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Devices.MosTechnology;

namespace WpfApp4.Emu.Machines.C64.Cartridges;

/// <summary>
/// SwiftLink-232 and Turbo232: a 6551 with a 3.6864 MHz crystal in I/O 1 or I/O 2, interrupting on NMI, with DCD and DSR
/// swapped and the inputs pulled active. After the SwiftLink-232 application notes and "Turbo232 Programming".
/// </summary>
public sealed class SwiftLinkCartridge : IC64Cartridge
{
    private readonly bool _io2;
    private readonly bool _turbo;
    private int _enhancedSelect;

    public SwiftLinkCartridge(Mos6551 acia, bool io2, bool turbo)
    {
        Acia = acia ?? throw new ArgumentNullException(nameof(acia));
        _io2 = io2;
        _turbo = turbo;
        Acia.SwapDcdDsr = true;
        Acia.UnconnectedLines = new SerialDeviceLines(true, true, true, false);
        ApplyEnhancedSpeed();
    }

    public Mos6551 Acia { get; }

    public string Name => _turbo ? "Turbo232" : "SwiftLink-232";
    public int HardwareType => -1;
    public int SizeKb => 0;
    public bool Game => false;
    public bool Exrom => false;
    public bool Nmi => Acia.Irq;

    private bool Enhanced => _turbo && (Acia.Control & 0x0F) == 0;

    public byte ReadRoml(ushort offset) => 0xFF;
    public byte ReadRomh(ushort offset) => 0xFF;
    public byte ReadIo1(byte offset) => _io2 ? (byte)0xFF : ReadRegister(offset);
    public byte ReadIo2(byte offset) => _io2 ? ReadRegister(offset) : (byte)0xFF;

    public void WriteIo1(byte offset, byte value)
    {
        if (!_io2) WriteRegister(offset, value);
    }

    public void WriteIo2(byte offset, byte value)
    {
        if (_io2) WriteRegister(offset, value);
    }

    public void Advance(long cycles) => Acia.Advance(cycles);

    public void Reset()
    {
        _enhancedSelect = 0;
        Acia.Reset();
        ApplyEnhancedSpeed();
    }

    private byte ReadRegister(byte offset)
    {
        var register = _turbo ? offset & 0x1F : offset & 0x03;
        if (register < 4) return Acia.Read((uint)register);
        return register == 7 && _turbo ? (byte)((Enhanced ? 0x04 : 0) | _enhancedSelect) : (byte)0xFF;
    }

    private void WriteRegister(byte offset, byte value)
    {
        var register = _turbo ? offset & 0x1F : offset & 0x03;
        if (register < 4)
        {
            Acia.Write((uint)register, value);
            if (register == 3) ApplyEnhancedSpeed();
        }
        else if (register == 7 && Enhanced)
        {
            _enhancedSelect = value & 0x03;
            ApplyEnhancedSpeed();
        }
    }

    private void ApplyEnhancedSpeed() => Acia.EnhancedBaud = !Enhanced ? null : _enhancedSelect switch
    {
        0 => 230_400,
        1 => 115_200,
        2 => 57_600,
        _ => 0, // reserved: no clock
    };
}
