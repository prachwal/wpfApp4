using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.Commodore;

namespace WpfApp4.Emu.Machines.C128;

/// <summary>8722 memory mapping and the 8502 processor port. Device windows are supplied by the machine.</summary>
public sealed class C128Bus : IBus, IPortBus, IC64LoaderBus
{
    private readonly C128Roms _roms;
    private readonly byte[] _ram = new byte[0x20000];
    private readonly byte[] _mmu = new byte[12];
    private byte _direction, _port;

    public C128Bus(C128Roms roms)
    {
        ArgumentNullException.ThrowIfNull(roms);
        roms.Validate();
        _roms = roms;
        Reset(clearRam: true);
    }

    public bool Z80Selected => (_mmu[5] & 1) == 0;
    public bool C64Mode => (_mmu[5] & 0x40) != 0;
    public bool ColumnKey80 { get; set; }
    public int VicBank => (_mmu[6] >> 6) & 1;
    public Func<ushort, byte>? ReadIo { get; set; }
    public Action<ushort, byte>? WriteIo { get; set; }
    public byte ProcessorPins => (byte)((_port & _direction) | ~_direction);

    public void Reset(bool clearRam = false)
    {
        if (clearRam) Array.Clear(_ram);
        Array.Clear(_mmu);
        _mmu[9] = 1;
        _direction = 0x2F;
        _port = 0x37;
    }

    // The CPU adapters keep the address space independent of the currently selected processor.
    public byte Read(uint address) => Read8502((ushort)address);
    public void Write(uint address, byte value) => Write8502((ushort)address, value);
    public void LoadRam(int start, ReadOnlySpan<byte> data) => data.CopyTo(_ram.AsSpan(start));

    public byte Read8502(ushort address) => ReadMapped(address, false);
    public void Write8502(ushort address, byte value) => WriteMapped(address, value, false);
    public byte ReadZ80(ushort address) => ReadMapped(address, true);
    public void WriteZ80(ushort address, byte value) => WriteMapped(address, value, true);

    public byte In(ushort port) => port is >= 0xD000 and <= 0xDFFF ? ReadIoWindow(port) : (byte)0xFF;
    public void Out(ushort port, byte value)
    {
        if (port is >= 0xD000 and <= 0xDFFF) WriteIoWindow(port, value);
    }

    public byte ReadPhysical(int address) => _ram[address];
    public void WritePhysical(int address, byte value) => _ram[address] = value;
    public byte ReadVic(byte bank, ushort offset) => ReadVicMemory((bank << 14) | offset);
    public byte ReadVicMemory(int address)
    {
        int offset = address & 0xFFFF;
        if ((offset & 0x3000) == 0x1000 && (!C64Mode || (offset & 0x4000) == 0))
            return _roms.Character[(C64Mode ? 0x1000 : 0) | (offset & 0x0FFF)];
        return _ram[(VicBank << 16) | offset];
    }

    private byte ReadMapped(ushort address, bool z80)
    {
        if (!z80 && address < 2) return address == 0 ? _direction : ProcessorPins;
        if (!C64Mode && address is >= 0xFF00 and <= 0xFF04)
            return address == 0xFF00 ? _mmu[0] : _mmu[address - 0xFF00];
        if (!C64Mode && z80 && (_mmu[0] & 0x40) == 0 && address < 0x1000 && (_mmu[0] & 0x30) == 0)
            return _roms.System[0x1000 + address];
        if (!C64Mode && address < 0x200) return _ram[PageAddress(address)];
        if (C64Mode) return ReadC64(address);
        if (IsIo(address)) return ReadIoWindow(address);
        int bank = RamAddress(address);
        int high = (_mmu[0] >> 4) & 3;
        int middle = (_mmu[0] >> 2) & 3;
        if (address is >= 0x4000 and < 0x8000 && (_mmu[0] & 2) == 0) return _roms.Basic[address - 0x4000];
        if (address is >= 0x8000 and < 0xC000 && middle != 3)
            return middle == 0 ? _roms.Basic[address - 0x4000] : ReadFunction(middle, address);
        if (address >= 0xC000 && high != 3)
        {
            if (high != 0) return ReadFunction(high, address);
            return address is >= 0xD000 and < 0xE000 ? _roms.Character[address & 0x0FFF] : _roms.System[address - 0xC000];
        }
        return _ram[bank];
    }

    private void WriteMapped(ushort address, byte value, bool z80)
    {
        if (!z80 && address < 2)
        {
            if (address == 0) _direction = value; else _port = value;
            return;
        }
        if (!C64Mode && address is >= 0xFF00 and <= 0xFF04)
        {
            if (address == 0xFF00) _mmu[0] = value; else _mmu[0] = _mmu[address - 0xFF00];
            return;
        }
        if (!C64Mode && address < 0x200 && (!z80 || (_mmu[0] & 0x40) != 0))
        {
            _ram[PageAddress(address)] = value;
            return;
        }
        if (C64Mode)
        {
            if (C64Io(address)) WriteIoWindow(address, value); else _ram[address] = value;
            return;
        }
        if (IsIo(address)) { WriteIoWindow(address, value); return; }
        _ram[RamAddress(address)] = value;
    }

    private int PageAddress(ushort address)
    {
        int register = address < 0x100 ? 7 : 9;
        return ((_mmu[register + 1] & 1) << 16) | (_mmu[register] << 8) | (address & 0xFF);
    }

    private int RamAddress(ushort address)
    {
        int size = (_mmu[6] & 3) switch { 0 => 1024, 1 => 4096, 2 => 8192, _ => 16384 };
        bool common = ((_mmu[6] & 4) != 0 && address < size) || ((_mmu[6] & 8) != 0 && address >= 0x10000 - size);
        return (common ? 0 : (_mmu[0] & 0x40) << 10) | address;
    }

    private bool IsIo(ushort address) => address is >= 0xD000 and < 0xE000 && (_mmu[0] & 1) == 0;
    private bool C64Io(ushort address) => address is >= 0xD000 and < 0xE000
        && (ProcessorPins & 3) != 0 && (ProcessorPins & 4) != 0;

    private byte ReadC64(ushort address)
    {
        int pins = ProcessorPins;
        if (address is >= 0xA000 and < 0xC000 && (pins & 3) == 3) return _roms.C64Basic[address - 0xA000];
        if (address >= 0xE000 && (pins & 2) != 0) return _roms.C64Kernal[address - 0xE000];
        if (address is >= 0xD000 and < 0xE000 && (pins & 3) != 0)
            return (pins & 4) != 0 ? ReadIoWindow(address) : _roms.Character[0x1000 | (address & 0x0FFF)];
        return _ram[address];
    }

    private byte ReadFunction(int selection, ushort address)
    {
        byte[]? rom = selection == 1 ? _roms.InternalFunction : _roms.ExternalFunction;
        return rom is null ? (byte)0xFF : rom[address & 0x7FFF];
    }

    private byte ReadIoWindow(ushort address)
    {
        if (!C64Mode && address is >= 0xD500 and <= 0xD50B)
        {
            int index = address - 0xD500;
            return index switch
            {
                5 => (byte)(_mmu[5] | 0x36 | (ColumnKey80 ? 0 : 0x80)),
                6 => (byte)(_mmu[6] & 0x4F),
                8 or 10 => (byte)(_mmu[index] | 0xF0),
                11 => 0x20,
                _ => _mmu[index]
            };
        }
        return ReadIo?.Invoke(address) ?? 0xFF;
    }

    private void WriteIoWindow(ushort address, byte value)
    {
        if (!C64Mode && address is >= 0xD500 and <= 0xD50B)
        {
            int index = address - 0xD500;
            if (index != 11) _mmu[index] = value;
            return;
        }
        WriteIo?.Invoke(address, value);
    }

    public C128BusState Capture() => new((byte[])_ram.Clone(), (byte[])_mmu.Clone(), _direction, _port);
    public void Restore(C128BusState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Ram.Length != _ram.Length || state.Mmu.Length != _mmu.Length) throw new ArgumentException("Invalid C128 bus state.", nameof(state));
        state.Ram.CopyTo(_ram, 0);
        state.Mmu.CopyTo(_mmu, 0);
        _direction = state.Direction;
        _port = state.Port;
    }
}

public sealed record C128BusState(byte[] Ram, byte[] Mmu, byte Direction, byte Port);
