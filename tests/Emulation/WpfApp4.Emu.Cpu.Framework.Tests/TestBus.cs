using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Cpu.Framework.Tests;

/// <summary>Płaska pamięć 64 KiB dla testów.</summary>
internal sealed class TestBus : IBus
{
    public byte[] Memory { get; } = new byte[0x10000];

    public byte Read(uint address) => Memory[address & 0xFFFF];

    public void Write(uint address, byte value) => Memory[address & 0xFFFF] = value;
}
