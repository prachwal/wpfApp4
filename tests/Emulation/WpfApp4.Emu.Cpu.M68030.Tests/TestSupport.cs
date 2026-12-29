using System.Buffers.Binary;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Cpu.M68030;

namespace WpfApp4.Emu.Cpu.M68030.Tests;

internal sealed class SparseBus32 : IBus
{
    private readonly Dictionary<uint, byte> _mem = [];

    public byte Read(uint address) => _mem.TryGetValue(address, out var v) ? v : (byte)0;
    public void Write(uint address, byte value) => _mem[address] = value;

    public void WriteWord(uint address, ushort value)
    {
        Write(address, (byte)(value >> 8));
        Write(address + 1, (byte)value);
    }

    public void WriteLong(uint address, uint value)
    {
        WriteWord(address, (ushort)(value >> 16));
        WriteWord(address + 2, (ushort)value);
    }

    public ushort ReadWord(uint address) => (ushort)((Read(address) << 8) | Read(address + 1));

    public uint ReadLong(uint address) => ((uint)ReadWord(address) << 16) | ReadWord(address + 2);
}

internal sealed class FakeFpu : IM68kFpu
{
    public int Calls { get; private set; }
    public ushort LastOpcode { get; private set; }

    public bool TryExecute(Cpu68030 cpu, ushort opcode, out int cycles)
    {
        Calls++;
        LastOpcode = opcode;
        cycles = 10;
        return true;
    }

    public void Reset() => Calls = 0;
}
