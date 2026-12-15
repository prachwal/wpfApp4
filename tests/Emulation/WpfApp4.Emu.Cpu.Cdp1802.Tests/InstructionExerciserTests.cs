using WpfApp4.Emu.Cpu.Cdp1802;
using WpfApp4.Emu.Runtime.Memory;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>Exhaustive extension decoding and instruction timing against the ISA table.</summary>
public sealed class InstructionExerciserTests
{
    [Fact]
    public void Every_extension_position_has_the_documented_legality_and_cycle_count()
    {
        var registry = Cdp1804ExtendedRegistry.CreateFull();
        for (var code = 0; code < 256; code++)
        {
            var expectedCycles = ExpectedCycles(code);
            Assert.Equal(expectedCycles != 0, registry.Extended!.IsDefined((byte)code));
            var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
            memory.Write(0, 0x68);
            memory.Write(1, (byte)code);
            memory.Write(2, 0x12);
            memory.Write(3, 0x34);
            var cpu = new Cpu(memory, registry: registry);
            cpu.Step();
            cpu.State.X = 15;
            cpu.State.Registers[15] = 0x3000;
            cpu.Step();
            cpu.Step();
            if (expectedCycles == 0)
            {
                Assert.Equal((byte)code, cpu.State.TrapOpcode);
                Assert.Equal(StepStatus.Trapped, cpu.Step().Status);
                continue;
            }

            Assert.Null(cpu.State.Trap);
            var cycles = 2;
            do
            {
                Assert.Equal(StepStatus.Executed, cpu.Step().Status);
                cycles++;
                Assert.True(cycles <= 10, $"Opcode {code:X2} did not finish");
            }
            while (cpu.State.Cycle == MachineCycle.S1);

            Assert.True(cycles == expectedCycles, $"Opcode {code:X2}: expected {expectedCycles}, actual {cycles}");
        }
    }

    private static int ExpectedCycles(int code)
    {
        if (code <= 0x0D || code is 0x3E or 0x3F)
        {
            return 3;
        }

        if (code is (>= 0x20 and <= 0x2F) or (>= 0x60 and <= 0x6F) or (>= 0xA0 and <= 0xAF) or (>= 0xC0 and <= 0xCF))
        {
            return 5;
        }

        if (code is (>= 0xB0 and <= 0xBF) or 0x74 or 0x77 or 0x7C or 0x7F or 0xF4 or 0xF7 or 0xFC or 0xFF)
        {
            return 4;
        }

        if (code == 0x76)
        {
            return 6;
        }

        if (code is >= 0x80 and <= 0x8F)
        {
            return 10;
        }

        return code is >= 0x90 and <= 0x9F ? 8 : 0;
    }
}
