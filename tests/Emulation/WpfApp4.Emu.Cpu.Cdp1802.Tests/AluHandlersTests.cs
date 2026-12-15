using WpfApp4.Emu.Cpu.Cdp1802;
using WpfApp4.Emu.Cpu.Cdp1802.Trace;
using WpfApp4.Emu.Runtime.Memory;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>ALU tests: exhaustive operand pairs plus instruction-level semantics.</summary>
public sealed class AluHandlersTests
{
    [Fact]
    public void Add_matches_wider_arithmetic_for_all_operands_and_carries()
    {
        var alu = CreateAlu();
        for (var left = 0; left <= 0xFF; left++)
        {
            for (var right = 0; right <= 0xFF; right++)
            {
                foreach (var carryIn in new[] { false, true })
                {
                    var result = alu.Add((byte)left, (byte)right, carryIn, out var carry);
                    var expected = left + right + (carryIn ? 1 : 0);

                    Assert.Equal((byte)expected, result);
                    Assert.Equal(expected > 0xFF, carry);
                }
            }
        }
    }

    [Fact]
    public void Subtract_matches_wider_arithmetic_for_all_operands_and_borrows()
    {
        var alu = CreateAlu();
        for (var minuend = 0; minuend <= 0xFF; minuend++)
        {
            for (var subtrahend = 0; subtrahend <= 0xFF; subtrahend++)
            {
                foreach (var borrowIn in new[] { false, true })
                {
                    var result = alu.Subtract((byte)minuend, (byte)subtrahend, borrowIn, out var noBorrow);
                    var expected = minuend - subtrahend - (borrowIn ? 1 : 0);

                    Assert.Equal((byte)expected, result);
                    Assert.Equal(expected >= 0, noBorrow);
                }
            }
        }
    }

    [Fact]
    public void Logic_and_shifts_match_the_reference_formulas()
    {
        var alu = CreateAlu();
        for (var left = 0; left <= 0xFF; left++)
        {
            for (var right = 0; right <= 0xFF; right++)
            {
                Assert.Equal((byte)(left | right), alu.Or((byte)left, (byte)right));
                Assert.Equal((byte)(left & right), alu.And((byte)left, (byte)right));
                Assert.Equal((byte)(left ^ right), alu.Xor((byte)left, (byte)right));
            }

            foreach (var carryIn in new[] { false, true })
            {
                var rightResult = alu.ShiftRight((byte)left, carryIn, out var rightCarry);
                var leftResult = alu.ShiftLeft((byte)left, carryIn, out var leftCarry);

                Assert.Equal((byte)((left >> 1) | (carryIn ? 0x80 : 0)), rightResult);
                Assert.Equal((left & 0x01) != 0, rightCarry);
                Assert.Equal((byte)(((left << 1) & 0xFF) | (carryIn ? 1 : 0)), leftResult);
                Assert.Equal((left & 0x80) != 0, leftCarry);
            }
        }
    }

    [Fact]
    public void Add_immediate_sets_carry_and_increments_pc()
    {
        var (cpu, memory) = RunImmediate(0xFC, d: 0xFF, operand: 0x02);

        Assert.Equal((byte)0x01, cpu.State.D);
        Assert.True(cpu.State.DF);
        Assert.Equal((ushort)0x0003, cpu.State.Registers[0]);
        Assert.Equal((byte)0x02, memory.Read(0x0001));
    }

    [Fact]
    public void Adci_uses_the_incoming_data_flag()
    {
        var (withCarry, _) = RunImmediate(0x7C, d: 0x10, operand: 0x20, df: true);
        var (withoutCarry, _) = RunImmediate(0x7C, d: 0x10, operand: 0x20, df: false);

        Assert.Equal((byte)0x31, withCarry.State.D);
        Assert.Equal((byte)0x30, withoutCarry.State.D);
        Assert.False(withCarry.State.DF);
    }

    [Fact]
    public void Adc_reads_memory_through_x_and_reports_carry_out()
    {
        var (result, _) = RunRegister(0x74, d: 0xFF, memoryValue: 0x00, df: true);

        Assert.Equal((byte)0x00, result.State.D);
        Assert.True(result.State.DF);
    }

    [Fact]
    public void Sd_subtracts_d_from_memory()
    {
        var (result, _) = RunRegister(0xF5, d: 0x10, memoryValue: 0x30);

        Assert.Equal((byte)0x20, result.State.D);
        Assert.True(result.State.DF);
    }

    [Fact]
    public void Sm_subtracts_memory_from_d()
    {
        var (result, _) = RunRegister(0xF7, d: 0x30, memoryValue: 0x10);

        Assert.Equal((byte)0x20, result.State.D);
        Assert.True(result.State.DF);
    }

    [Fact]
    public void Smi_subtracts_immediate_and_sets_borrow()
    {
        var (noBorrow, _) = RunImmediate(0xFF, d: 0x30, operand: 0x10);
        var (borrow, _) = RunImmediate(0xFF, d: 0x10, operand: 0x30);

        Assert.Equal((byte)0x20, noBorrow.State.D);
        Assert.True(noBorrow.State.DF);
        Assert.Equal((byte)0xE0, borrow.State.D);
        Assert.False(borrow.State.DF);
    }

    [Fact]
    public void Sdb_uses_memory_through_x_and_the_incoming_borrow()
    {
        var (withCarry, _) = RunRegister(0x75, d: 0x01, memoryValue: 0x05, df: true);
        var (withBorrow, _) = RunRegister(0x75, d: 0x01, memoryValue: 0x05, df: false);

        Assert.Equal((byte)0x04, withCarry.State.D);
        Assert.Equal((byte)0x03, withBorrow.State.D);
    }

    [Fact]
    public void Smb_subtracts_memory_through_x_with_the_incoming_borrow()
    {
        var (withCarry, _) = RunRegister(0x77, d: 0x05, memoryValue: 0x02, df: true);
        var (withBorrow, _) = RunRegister(0x77, d: 0x05, memoryValue: 0x02, df: false);

        Assert.Equal((byte)0x03, withCarry.State.D);
        Assert.Equal((byte)0x02, withBorrow.State.D);
    }

    [Fact]
    public void Subtraction_sets_df_when_there_is_no_borrow()
    {
        var (noBorrow, _) = RunImmediate(0xFD, d: 0x10, operand: 0x30, df: true);
        var (borrow, _) = RunImmediate(0xFD, d: 0x30, operand: 0x10, df: true);

        Assert.Equal((byte)0x20, noBorrow.State.D);
        Assert.True(noBorrow.State.DF);
        Assert.Equal((byte)0xE0, borrow.State.D);
        Assert.False(borrow.State.DF);
    }

    [Fact]
    public void Sdbi_and_smbi_apply_the_incoming_borrow()
    {
        var (sdbCarry, _) = RunImmediate(0x7D, d: 0x01, operand: 0x05, df: true);
        var (sdbBorrow, _) = RunImmediate(0x7D, d: 0x01, operand: 0x05, df: false);
        var (smbiCarry, _) = RunImmediate(0x7F, d: 0x05, operand: 0x02, df: true);
        var (smbiBorrow, _) = RunImmediate(0x7F, d: 0x05, operand: 0x02, df: false);

        Assert.Equal((byte)0x04, sdbCarry.State.D);
        Assert.True(sdbCarry.State.DF);
        Assert.Equal((byte)0x03, sdbBorrow.State.D);
        Assert.True(sdbBorrow.State.DF);
        Assert.Equal((byte)0x03, smbiCarry.State.D);
        Assert.True(smbiCarry.State.DF);
        Assert.Equal((byte)0x02, smbiBorrow.State.D);
        Assert.True(smbiBorrow.State.DF);
    }

    [Fact]
    public void Register_arithmetic_uses_memory_at_x()
    {
        var (cpu, _) = RunRegister(0xF4, d: 0x0F, memoryValue: 0x02);

        Assert.Equal((byte)0x11, cpu.State.D);
        Assert.False(cpu.State.DF);
    }

    [Fact]
    public void Add_and_adi_ignore_the_incoming_data_flag()
    {
        var register = RunRegister(0xF4, d: 0x10, memoryValue: 0x20, df: true);
        var immediate = RunImmediate(0xFC, d: 0x10, operand: 0x20, df: true);

        Assert.Equal((byte)0x30, register.Cpu.State.D);
        Assert.Equal((byte)0x30, immediate.Cpu.State.D);
        Assert.False(register.Cpu.State.DF);
    }

    [Fact]
    public void Sd_and_sm_ignore_the_incoming_data_flag()
    {
        var sd = RunRegister(0xF5, d: 0x10, memoryValue: 0x30, df: true);
        var sm = RunRegister(0xF7, d: 0x30, memoryValue: 0x10, df: true);

        Assert.Equal((byte)0x20, sd.Cpu.State.D);
        Assert.Equal((byte)0x20, sm.Cpu.State.D);
    }

    [Fact]
    public void Smi_ignores_the_incoming_data_flag()
    {
        var result = RunImmediate(0xFF, d: 0x30, operand: 0x10, df: true);

        Assert.Equal((byte)0x20, result.Cpu.State.D);
        Assert.True(result.Cpu.State.DF);
    }

    [Fact]
    public void Logic_operations_compute_the_result_and_preserve_df()
    {
        var expected = new Dictionary<byte, byte>
        {
            [0xF1] = 0xAF,
            [0xF2] = 0x0A,
            [0xF3] = 0xA5,
        };
        foreach (var (opcode, value) in expected)
        {
            var (cpu, _) = RunRegister(opcode, d: 0xAA, memoryValue: 0x0F, df: true);

            Assert.Equal(value, cpu.State.D);
            Assert.True(cpu.State.DF);
        }

        var immediateExpected = new Dictionary<byte, byte>
        {
            [0xF9] = 0xAF,
            [0xFA] = 0x0A,
            [0xFB] = 0xA5,
        };
        foreach (var (opcode, value) in immediateExpected)
        {
            var (cpu, _) = RunImmediate(opcode, d: 0xAA, operand: 0x0F, df: true);

            Assert.Equal(value, cpu.State.D);
            Assert.True(cpu.State.DF);
        }
    }

    [Fact]
    public void Shifts_rotate_through_df()
    {
        var (shrc, _) = RunInstruction(0x76, d: 0x01, df: true);
        var (shlc, _) = RunInstruction(0x7E, d: 0x80, df: true);
        var (shr, _) = RunInstruction(0xF6, d: 0x03, df: true);
        var (shl, _) = RunInstruction(0xFE, d: 0x81, df: false);

        Assert.Equal((byte)0x80, shrc.State.D);
        Assert.True(shrc.State.DF);
        Assert.Equal((byte)0x01, shlc.State.D);
        Assert.True(shlc.State.DF);
        Assert.Equal((byte)0x01, shr.State.D);
        Assert.True(shr.State.DF);
        Assert.Equal((byte)0x02, shl.State.D);
        Assert.True(shl.State.DF);

        var (shlWithCarry, _) = RunInstruction(0xFE, d: 0x00, df: true);
        var (shlcWithCarry, _) = RunInstruction(0x7E, d: 0x00, df: true);
        Assert.Equal((byte)0x00, shlWithCarry.State.D);
        Assert.False(shlWithCarry.State.DF);
        Assert.Equal((byte)0x01, shlcWithCarry.State.D);
        Assert.False(shlcWithCarry.State.DF);
    }

    [Fact]
    public void Shl_does_not_fetch_an_operand_and_commits_two_eight_clock_cycles()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0xFE);
        memory.Write(1, 0x42);
        var observer = new CycleTraceObserver(memory, Cdp1802Profile.Hardware);
        var cpu = new Cpu(observer, observer: observer);
        cpu.Step();
        var before = cpu.State.Registers[0];
        cpu.Step();
        cpu.Step();

        var entries = observer.Capture().Entries.ToArray();
        Assert.Equal(MachineCycle.S1, entries[2].Cycle);
        Assert.Equal(8, entries[2].ClocksAfter - entries[2].ClocksBefore);
        Assert.Single(entries[1].Transfers.ToArray());
        Assert.Empty(entries[2].Transfers.ToArray());
        Assert.Equal(before + 1, cpu.State.Registers[0]);
        Assert.Equal((byte)0x00, cpu.State.D);

        cpu.Step();
        var next = observer.Capture().Entries.ToArray()[3];
        Assert.Equal(MachineCycle.S0, next.Cycle);
        Assert.Equal((byte)0x42, next.Opcode);
    }

    [Fact]
    public void Immediate_operand_is_read_before_the_increment()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, 0xFC);
        memory.Write(1, 0x02);
        var observer = new CycleTraceObserver(memory, Cdp1802Profile.Hardware);
        var cpu = new Cpu(observer, observer: observer);
        cpu.Step();
        cpu.Step();
        cpu.Step();

        var transfers = observer.Capture().Entries.ToArray()[2].Transfers.ToArray();
        Assert.Single(transfers);
        Assert.Equal(TraceTransferKind.Read, transfers[0].Kind);
        Assert.Equal((ushort)0x0001, transfers[0].Address);
        Assert.Equal((byte)0x02, transfers[0].Value);
        Assert.Equal((ushort)0x0002, cpu.State.Registers[0]);
    }

    private static AluComponent CreateAlu()
    {
        var alu = new AluComponent();
        alu.Attach(new CpuHost(new MemoryMapBuilder().Ram(0, 0x10000).Build()));
        return alu;
    }

    private static (Cpu Cpu, CompiledMemoryMap Memory) RunImmediate(
        byte opcode,
        byte d,
        byte operand,
        bool df = false)
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, opcode);
        memory.Write(1, operand);
        memory.Write(2, 0x00);
        var cpu = new Cpu(memory);
        cpu.Step();
        cpu.State.X = 5;
        cpu.State.Registers[5] = 0x0400;
        memory.Write(0x0400, 0xEE);
        cpu.State.D = d;
        cpu.State.DF = df;
        cpu.Run(100);
        return (cpu, memory);
    }

    private static (Cpu Cpu, CompiledMemoryMap Memory) RunRegister(
        byte opcode,
        byte d,
        byte memoryValue,
        bool df = false)
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, opcode);
        memory.Write(1, 0x00);
        memory.Write(0x0300, memoryValue);
        var cpu = new Cpu(memory);
        cpu.Step();
        cpu.State.X = 3;
        cpu.State.Registers[3] = 0x0300;
        cpu.State.D = d;
        cpu.State.DF = df;
        cpu.Run(100);
        return (cpu, memory);
    }

    private static (Cpu Cpu, CompiledMemoryMap Memory) RunInstruction(byte opcode, byte d, bool df)
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        memory.Write(0, opcode);
        memory.Write(1, 0x00);
        var cpu = new Cpu(memory);
        cpu.Step();
        cpu.State.X = 5;
        cpu.State.Registers[5] = 0x0400;
        memory.Write(0x0400, 0xEE);
        cpu.State.D = d;
        cpu.State.DF = df;
        cpu.Run(100);
        return (cpu, memory);
    }
}
