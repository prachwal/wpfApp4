using WpfApp4.Emu.Cpu.Cdp1802;
using WpfApp4.Emu.Runtime.Memory;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>Branches, skips and context instructions.</summary>
public sealed class ControlFlowHandlersTests
{
    [Fact]
    public void Branch_takes_the_page_of_the_operand()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0x12FF, 0x30);
        memory.Write(0x1300, 0x34);
        var cpu = Start(memory, 1, 0x12FF, register: 1);

        cpu.Step();
        cpu.Step();

        Assert.Equal((ushort)0x1334, cpu.State.Registers[1]);
    }

    [Fact]
    public void Branch_not_taken_advances_past_the_operand()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0x12FF, 0x3A);
        memory.Write(0x1300, 0x34);
        var cpu = Start(memory, 1, 0x12FF, register: 1);
        cpu.State.D = 0x00;

        cpu.Step();
        cpu.Step();

        Assert.Equal((ushort)0x1301, cpu.State.Registers[1]);
    }

    [Theory]
    [InlineData((byte)0x32, (byte)0x00, 0x0210)]
    [InlineData((byte)0x32, (byte)0x01, 0x0202)]
    [InlineData((byte)0x3A, (byte)0x01, 0x0210)]
    [InlineData((byte)0x3A, (byte)0x00, 0x0202)]
    public void Zero_branches_follow_the_data_register(byte opcode, byte data, ushort expected)
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0x0200, opcode);
        memory.Write(0x0201, 0x10);
        var cpu = Start(memory, 1, 0x0200, register: 1);
        cpu.State.D = data;

        cpu.Step();
        cpu.Step();

        Assert.Equal(expected, cpu.State.Registers[1]);
    }

    [Theory]
    [InlineData(true, 0x0210)]
    [InlineData(false, 0x0202)]
    public void Data_flag_branches_follow_df(bool df, ushort expected)
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0x0200, 0x33);
        memory.Write(0x0201, 0x10);
        var cpu = Start(memory, 1, 0x0200, register: 1);
        cpu.State.DF = df;

        cpu.Step();
        cpu.Step();

        Assert.Equal(expected, cpu.State.Registers[1]);
    }

    [Theory]
    [InlineData(true, 0x0200)]
    [InlineData(false, 0x0201)]
    public void Q_branch_uses_the_q_latch(bool q, ushort expectedHighByteOffset)
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0x0200, 0x31);
        memory.Write(0x0201, 0x10);
        var cpu = Start(memory, 1, 0x0200, register: 1);
        cpu.State.Q = q;

        cpu.Step();
        cpu.Step();

        Assert.Equal(expectedHighByteOffset == 0x0200 ? 0x0210 : 0x0202, cpu.State.Registers[1]);
    }

    [Fact]
    public void External_flag_branch_uses_the_pin_input()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0x0200, 0x34);
        memory.Write(0x0201, 0x10);
        var pins = new LinePins { Ef1 = true };
        var cpu = Start(memory, 1, 0x0200, register: 1, pins: pins);

        cpu.Step();
        cpu.Step();

        Assert.Equal((ushort)0x0210, cpu.State.Registers[1]);
    }

    [Fact]
    public void Skip_advances_past_the_next_byte()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0x0200, 0x38);
        memory.Write(0x0201, 0xFF);
        memory.Write(0x0202, 0x00);
        var cpu = Start(memory, 1, 0x0200, register: 1);

        cpu.Step();
        cpu.Step();

        Assert.Equal((ushort)0x0202, cpu.State.Registers[1]);
    }

    [Fact]
    public void Long_branch_reads_two_bytes_and_jumps()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0x0200, 0xC0);
        memory.Write(0x0201, 0x03);
        memory.Write(0x0202, 0x00);
        var cpu = Start(memory, 1, 0x0200, register: 1);

        cpu.Step();
        cpu.Step();
        cpu.Step();

        Assert.Equal((ushort)0x0300, cpu.State.Registers[1]);
    }

    [Fact]
    public void Failed_long_branch_skips_both_operands()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0x0200, 0xCA);
        memory.Write(0x0201, 0x03);
        memory.Write(0x0202, 0x00);
        var cpu = Start(memory, 1, 0x0200, register: 1);
        cpu.State.D = 0x00;

        cpu.Step();
        cpu.Step();
        cpu.Step();

        Assert.Equal((ushort)0x0203, cpu.State.Registers[1]);
    }

    [Fact]
    public void Long_skip_moves_two_bytes_only_when_taken()
    {
        var taken = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        taken.Write(0x0200, 0xC8);
        var withSkip = Start(taken, 1, 0x0200, register: 1);
        var skipped = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        skipped.Write(0x0200, 0xC5);
        var withoutSkip = Start(skipped, 1, 0x0200, register: 1);
        withoutSkip.State.Q = true;

        RunThreeCycles(withSkip);
        RunThreeCycles(withoutSkip);

        Assert.Equal((ushort)0x0203, withSkip.State.Registers[1]);
        Assert.Equal((ushort)0x0201, withoutSkip.State.Registers[1]);
    }

    [Fact]
    public void Sep_and_sex_select_registers_in_two_cycles()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0xD3);
        memory.Write(1, 0xE5);
        var cpu = new Cpu(memory);
        cpu.Step();
        cpu.State.Registers[3] = 1;

        var sep = cpu.Step().Clocks + cpu.Step().Clocks;
        var sex = cpu.Step().Clocks + cpu.Step().Clocks;

        Assert.Equal(16, sep);
        Assert.Equal(16, sex);
        Assert.Equal((byte)3, cpu.State.P);
        Assert.Equal((byte)5, cpu.State.X);
    }

    [Fact]
    public void Sav_stores_t_at_rx()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x78);
        var cpu = Start(memory, 1, 0, register: 1);
        cpu.State.X = 2;
        cpu.State.Registers[2] = 0x0300;
        cpu.State.T = 0x5A;

        TwoCycles(cpu);

        Assert.Equal((byte)0x5A, memory.Read(0x0300));
        Assert.Equal((ushort)0x0300, cpu.State.Registers[2]);
    }

    [Fact]
    public void Mark_saves_context_and_switches_x_to_p()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x79);
        var cpu = Start(memory, 3, 0, register: 3);
        cpu.State.P = 3;
        cpu.State.X = 7;
        cpu.State.Registers[2] = 0x0300;

        TwoCycles(cpu);

        Assert.Equal((byte)0x73, cpu.State.T);
        Assert.Equal((byte)0x73, memory.Read(0x0300));
        Assert.Equal((byte)3, cpu.State.X);
        Assert.Equal((ushort)0x02FF, cpu.State.Registers[2]);
    }

    [Fact]
    public void Ret_pops_the_old_rx_and_restores_selectors()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x70);
        memory.Write(0x0300, 0x73);
        var cpu = Start(memory, 1, 0, register: 1);
        cpu.State.X = 5;
        cpu.State.Registers[5] = 0x0300;

        TwoCycles(cpu);

        Assert.Equal((byte)7, cpu.State.X);
        Assert.Equal((byte)3, cpu.State.P);
        Assert.Equal((ushort)0x0301, cpu.State.Registers[5]);
        Assert.True(cpu.State.IE);
    }

    [Fact]
    public void Dis_saves_t_and_disables_interrupts()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x71);
        memory.Write(0x0300, 0x73);
        var cpu = Start(memory, 1, 0, register: 1);
        cpu.State.X = 5;
        cpu.State.Registers[5] = 0x0300;
        cpu.State.T = 0x11;
        cpu.State.IE = true;

        TwoCycles(cpu);

        Assert.Equal((byte)0x73, memory.Read(0x0300));
        Assert.Equal((ushort)0x0301, cpu.State.Registers[5]);
        Assert.Equal((byte)7, cpu.State.X);
        Assert.False(cpu.State.IE);
    }

    [Fact]
    public void Ret_with_x_equal_to_p_increments_before_switching()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0x0300, 0x70);
        memory.Write(0x0301, 0x33);
        var cpu = Start(memory, 3, 0x0300, register: 3);
        cpu.State.X = 3;

        TwoCycles(cpu);

        Assert.Equal((byte)3, cpu.State.X);
        Assert.Equal((byte)3, cpu.State.P);
        Assert.Equal((ushort)0x0302, cpu.State.Registers[3]);
    }

    [Theory]
    [InlineData((byte)0x39, true, 0x0202)]
    [InlineData((byte)0x39, false, 0x0210)]
    [InlineData((byte)0x3B, true, 0x0202)]
    [InlineData((byte)0x3B, false, 0x0210)]
    [InlineData((byte)0x3C, true, 0x0202)]
    [InlineData((byte)0x3C, false, 0x0210)]
    [InlineData((byte)0x3F, true, 0x0202)]
    [InlineData((byte)0x3F, false, 0x0210)]
    public void Inverted_branches_use_the_expected_condition(byte opcode, bool input, ushort expected)
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0x0200, opcode);
        memory.Write(0x0201, 0x10);
        var pins = new LinePins { Ef1 = input, Ef4 = input };
        var cpu = Start(memory, 1, 0x0200, register: 1, pins: pins);
        cpu.State.Q = input;
        cpu.State.DF = input;

        TwoCycles(cpu);

        Assert.Equal(expected, cpu.State.Registers[1]);
    }

    [Theory]
    [InlineData((byte)0x35, 2, true, 0x0210)]
    [InlineData((byte)0x35, 2, false, 0x0202)]
    [InlineData((byte)0x36, 3, true, 0x0210)]
    [InlineData((byte)0x36, 3, false, 0x0202)]
    [InlineData((byte)0x37, 4, true, 0x0210)]
    [InlineData((byte)0x37, 4, false, 0x0202)]
    [InlineData((byte)0x3D, 2, true, 0x0202)]
    [InlineData((byte)0x3D, 2, false, 0x0210)]
    [InlineData((byte)0x3E, 3, true, 0x0202)]
    [InlineData((byte)0x3E, 3, false, 0x0210)]
    public void Each_external_flag_input_is_read_independently(
        byte opcode,
        int pin,
        bool asserted,
        ushort expected)
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0x0200, opcode);
        memory.Write(0x0201, 0x10);
        var pins = new LinePins { Ef1 = true };
        switch (pin)
        {
            case 2:
                pins.Ef1 = false;
                pins.Ef2 = asserted;
                break;
            case 3:
                pins.Ef1 = false;
                pins.Ef3 = asserted;
                break;
            default:
                pins.Ef1 = false;
                pins.Ef4 = asserted;
                break;
        }

        var cpu = Start(memory, 1, 0x0200, register: 1, pins: pins);
        TwoCycles(cpu);

        Assert.Equal(expected, cpu.State.Registers[1]);
    }

    [Theory]
    [InlineData(true, 0x0203)]
    [InlineData(false, 0x0201)]
    public void Long_skip_on_interrupt_enable_follows_ie(bool ie, ushort expected)
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0x0200, 0xCC);
        var cpu = Start(memory, 1, 0x0200, register: 1);
        cpu.State.IE = ie;

        RunThreeCycles(cpu);

        Assert.Equal(expected, cpu.State.Registers[1]);
    }

    [Fact]
    public void Inc_and_dec_wrap_the_register()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0x12);
        var incremented = Start(memory, 1, 0, register: 1);
        incremented.State.Registers[2] = 0xFFFF;
        TwoCycles(incremented);

        var wrapped = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        wrapped.Write(0, 0x22);
        var decremented = Start(wrapped, 1, 0, register: 1);
        decremented.State.Registers[2] = 0x0000;
        TwoCycles(decremented);

        Assert.Equal((ushort)0x0000, incremented.State.Registers[2]);
        Assert.Equal((ushort)0xFFFF, decremented.State.Registers[2]);
    }

    private static Cpu Start(
        CompiledMemoryMap memory,
        byte p,
        ushort address,
        byte register,
        LinePins? pins = null)
    {
        var cpu = new Cpu(memory, pins: pins);
        cpu.Step();
        cpu.State.P = p;
        cpu.State.Registers[register] = address;
        return cpu;
    }

    private static void TwoCycles(Cpu cpu)
    {
        cpu.Step();
        cpu.Step();
    }

    private static void RunThreeCycles(Cpu cpu)
    {
        cpu.Step();
        cpu.Step();
        cpu.Step();
    }
}
