using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.ChipDemos.Tools;

public sealed class ChipBus
{
    private readonly Func<int, byte> _read;
    private readonly Action<int, byte> _write;
    private ChipBus(IDevice device, Func<int, byte> read, Action<int, byte> write) { Device = device; _read = read; _write = write; }
    public IDevice Device { get; }
    public byte Read(int register) => _read(register);
    public void Write(int register, byte value) => _write(register, value);
    public static ChipBus Memory(IMemoryMapped device) { ArgumentNullException.ThrowIfNull(device); return new(device, register => device.Read((uint)ValidateRegister(register)), (register, value) => device.Write((uint)ValidateRegister(register), value)); }
    public static ChipBus Ports(IPortMapped device, ushort basePort = 0) { ArgumentNullException.ThrowIfNull(device); return new(device, register => device.In((ushort)(basePort + ValidateRegister(register))), (register, value) => device.Out((ushort)(basePort + ValidateRegister(register)), value)); }
    /// <summary>Magistrala z własnymi funkcjami odczytu i zapisu (układ bez mapy portów, np. Covox). Numer rejestru idzie do funkcji bez sprawdzania zakresu.</summary>
    public static ChipBus Custom(IDevice device, Func<int, byte> read, Action<int, byte> write) { ArgumentNullException.ThrowIfNull(device); ArgumentNullException.ThrowIfNull(read); ArgumentNullException.ThrowIfNull(write); return new(device, read, write); }
    public static ChipBus Indexed(IMemoryMapped device, int selectOffset, int dataOffset)
    {
        ArgumentNullException.ThrowIfNull(device);
        ValidateRegister(selectOffset); ValidateRegister(dataOffset);
        return new(device, register => { device.Write((uint)selectOffset, (byte)ValidateRegister(register)); return device.Read((uint)dataOffset); }, (register, value) => { device.Write((uint)selectOffset, (byte)ValidateRegister(register)); device.Write((uint)dataOffset, value); });
    }
    private static int ValidateRegister(int register) => register is >= 0 and <= byte.MaxValue ? register : throw new ArgumentOutOfRangeException(nameof(register));
}
