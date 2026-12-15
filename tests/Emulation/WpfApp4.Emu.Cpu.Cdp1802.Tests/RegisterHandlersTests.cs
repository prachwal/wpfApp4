using WpfApp4.Emu.Cpu.Cdp1802;
using WpfApp4.Emu.Runtime.Memory;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>Register-transfer handler tests (LDN/LDA/STR, LDX/LDXA/STXD, IRX, GLO/GHI/PLO/PHI).</summary>
public sealed class RegisterHandlersTests
{
    [Theory]
    [InlineData((byte)0x01, 1)]
    [InlineData((byte)0x0F, 15)]
    public void Ldn_loads_the_byte_addressed_by_register(byte opcode, int register)
    {
        var cpu = RunProgram(opcode, configure: state => state.Registers[register] = 0x0200);

        Assert.Equal((byte)0x5A, cpu.State.D);
        Assert.Equal((ushort)0x0200, cpu.State.Registers[register]);
    }

    [Fact]
    public void Ldn_uses_only_the_selected_register()
    {
        var cpu = RunProgram(0x02, configure: state => state.Registers[2] = 0x0300, memoryAddress: 0x0300);

        Assert.Equal((byte)0x5A, cpu.State.D);
        Assert.Equal((ushort)0x0300, cpu.State.Registers[2]);
        Assert.Equal((ushort)0x0002, cpu.State.Registers[0]);
    }

    [Theory]
    [InlineData((byte)0x41, 1)]
    [InlineData((byte)0x4F, 15)]
    public void Lda_loads_and_increments_the_register(byte opcode, int register)
    {
        var cpu = RunProgram(opcode, configure: state => state.Registers[register] = 0x0200);

        Assert.Equal((byte)0x5A, cpu.State.D);
        Assert.Equal((ushort)0x0201, cpu.State.Registers[register]);
    }

    [Fact]
    public void Lda_wraps_the_register_at_ffff()
    {
        var cpu = RunProgram(0x41, configure: state => state.Registers[1] = 0xFFFF, memoryAddress: 0xFFFF);

        Assert.Equal((byte)0x5A, cpu.State.D);
        Assert.Equal((ushort)0x0000, cpu.State.Registers[1]);
    }

    [Fact]
    public void Str_stores_without_incrementing()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x51);
        memory.Write(1, 0x00);
        var state = new CpuState();
        state.Registers[1] = 0x0200;
        state.D = 0x42;
        var cpu = new Cpu(memory, state);

        cpu.Run(100);

        Assert.Equal((byte)0x42, memory.Read(0x0200));
        Assert.Equal((ushort)0x0200, cpu.State.Registers[1]);
    }

    [Theory]
    [InlineData((byte)0x81, 0x1234, 0x34)]
    [InlineData((byte)0x8F, 0xABCD, 0xCD)]
    public void Glo_loads_the_low_byte(byte opcode, int value, int expected)
    {
        var cpu = RunProgram(opcode, configure: state => state.Registers[opcode & 0x0F] = (ushort)value);

        Assert.Equal((byte)expected, cpu.State.D);
    }

    [Theory]
    [InlineData((byte)0x91, 0x1234, 0x12)]
    [InlineData((byte)0x9F, 0xABCD, 0xAB)]
    public void Ghi_loads_the_high_byte(byte opcode, int value, int expected)
    {
        var cpu = RunProgram(opcode, configure: state => state.Registers[opcode & 0x0F] = (ushort)value);

        Assert.Equal((byte)expected, cpu.State.D);
    }

    [Fact]
    public void Plo_writes_only_the_low_byte()
    {
        var cpu = RunProgram(0xA2, configure: state =>
        {
            state.Registers[2] = 0x1234;
            state.D = 0x42;
        });

        Assert.Equal((ushort)0x1242, cpu.State.Registers[2]);
    }

    [Fact]
    public void Phi_writes_only_the_high_byte()
    {
        var cpu = RunProgram(0xB2, configure: state =>
        {
            state.Registers[2] = 0x1234;
            state.D = 0x42;
        });

        Assert.Equal((ushort)0x4234, cpu.State.Registers[2]);
    }

    [Fact]
    public void Data_flag_is_preserved_by_transfers()
    {
        var cpu = RunProgram(0x01, configure: state =>
        {
            state.Registers[1] = 0x0200;
            state.DF = true;
        });

        Assert.True(cpu.State.DF);
    }

    internal static Cpu RunProgram(
        byte opcode,
        Action<CpuState>? configure = null,
        ushort memoryAddress = 0x0200,
        byte operand = 0x5A)
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, opcode);
        memory.Write(1, 0x00);
        memory.Write(memoryAddress, operand);
        var cpu = new Cpu(memory);
        cpu.Step();
        configure?.Invoke(cpu.State);
        cpu.Run(100);
        return cpu;
    }
}
