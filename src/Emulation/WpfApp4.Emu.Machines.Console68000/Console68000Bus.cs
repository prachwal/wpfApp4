using System.Buffers.Binary;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.M68000;

namespace WpfApp4.Emu.Machines.Console68000;

/// <summary>24-bit 68000 console bus: RAM, immutable monitor ROM and four byte-wide console registers.</summary>
public sealed class Console68000Bus : IDirectBigEndianRamBus, IDevice
{
    public const int RamSize = 0x100000;
    public const uint RomStart = 0xF00000;
    public const uint OutputAddress = 0xFF0000;
    public const uint StatusAddress = 0xFF0002;
    public const uint InputAddress = 0xFF0004;
    public const uint ControlAddress = 0xFF0006;
    private readonly byte[] _rom;
    private readonly byte[] _input = new byte[64];
    private int _inputRead;
    private int _inputCount;
    private byte _control;
    private Cpu68000? _cpu;

    public Console68000Bus(byte[] rom, Action<byte> output)
    {
        ArgumentNullException.ThrowIfNull(rom);
        ArgumentNullException.ThrowIfNull(output);
        if (rom.Length != 0x10000) throw new ArgumentException("ROM must be 64 KiB.", nameof(rom));
        _rom = rom.ToArray();
        Output = output;
    }

    public byte[] DirectRam { get; } = new byte[RamSize];
    public uint DirectRamEnd => RamSize;
    public string Name => "Console 68000 bus";
    public Action<byte> Output { get; }
    public bool IrqEnabled => (_control & 1) != 0;
    public bool InputAvailable => _inputCount != 0;

    public void AttachCpu(Cpu68000 cpu)
    {
        _cpu = cpu;
        UpdateInterrupt();
    }

    public void Reset() => ResetInput();

    public void Advance(long cycles) => UpdateInterrupt();

    public Console68000BusSnapshot Capture() => new([.. Enumerable.Range(0, _inputCount).Select(index => _input[(_inputRead + index) % _input.Length])], _control);

    public void Restore(Console68000BusSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.PendingInput is not { Length: <= 64 }) throw new ArgumentException("Invalid console input snapshot.", nameof(snapshot));
        _inputRead = 0;
        _inputCount = snapshot.PendingInput.Length;
        snapshot.PendingInput.CopyTo(_input, 0);
        _control = snapshot.Control;
        UpdateInterrupt();
    }

    public void EnqueueInput(byte value)
    {
        if (_inputCount == _input.Length) return;
        _input[(_inputRead + _inputCount) % _input.Length] = value;
        _inputCount++;
        UpdateInterrupt();
    }

    public byte Read(uint address) => ReadByte(address & 0xFFFFFF, M68kFunctionCode.UserData);

    public void Write(uint address, byte value) => WriteByte(address & 0xFFFFFF, value, M68kFunctionCode.UserData);

    public byte ReadByte(uint address, M68kFunctionCode functionCode)
    {
        if (address < RamSize) return DirectRam[address];
        if (address is >= RomStart and < RomStart + 0x10000) return _rom[address - RomStart];
        return address switch
        {
            OutputAddress or (OutputAddress + 1) or (StatusAddress + 1) or (InputAddress + 1) or (ControlAddress + 1) => 0,
            StatusAddress => (byte)(_inputCount > 0 ? 1 : 0),
            InputAddress => _inputCount == 0 ? (byte)0 : PopInput(),
            ControlAddress => _control,
            _ => 0xFF
        };
    }

    public void WriteByte(uint address, byte value, M68kFunctionCode functionCode)
    {
        if (address < RamSize) { DirectRam[address] = value; return; }
        if (address is >= RomStart and < RomStart + 0x10000) return;
        switch (address)
        {
            case OutputAddress: Output(value); break;
            case ControlAddress: _control = value; UpdateInterrupt(); break;
        }
    }

    public ushort ReadWordBigEndian(uint address, M68kFunctionCode functionCode) =>
        (ushort)((ReadByte(address, functionCode) << 8) | ReadByte(address + 1, functionCode));

    public void WriteWordBigEndian(uint address, ushort value, M68kFunctionCode functionCode)
    {
        WriteByte(address, (byte)(value >> 8), functionCode);
        WriteByte(address + 1, (byte)value, functionCode);
    }

    public void ResetInput() { _inputRead = 0; _inputCount = 0; _control = 0; UpdateInterrupt(); }

    private byte PopInput()
    {
        byte result = _input[_inputRead];
        _inputRead = (_inputRead + 1) % _input.Length;
        _inputCount--;
        UpdateInterrupt();
        return result;
    }

    private void UpdateInterrupt() => _cpu?.SetInterruptLevel(IrqEnabled && _inputCount > 0 ? 1 : 0);
}
