using WpfApp4.Emu.Cpu.Cdp1802;
using WpfApp4.Emu.Runtime.Memory;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>Properties of cycle budgeting across timing profiles.</summary>
public sealed class CyclePropertyTests
{
    [Fact]
    public void Run_matches_whole_steps_for_every_budget_and_both_init_profiles()
    {
        foreach (var profile in new[] { Cdp1802Profile.Hardware, Cdp1802Profile.MameCompatibility })
        {
            for (var budget = 0; budget <= 200; budget++)
            {
                var runMemory = Program();
                var stepMemory = Program();
                var run = new Cpu(runMemory, profile: profile);
                var step = new Cpu(stepMemory, profile: profile);
                var result = run.Run(budget);
                var spent = 0;
                var nextCost = profile.Timing.InitCycleClocks;
                while (spent + nextCost <= budget)
                {
                    var cycle = step.Step();
                    Assert.Equal(nextCost, cycle.Clocks);
                    spent += cycle.Clocks;
                    nextCost = profile.Timing.NormalCycleClocks;
                }

                Assert.Equal(StepStatus.BudgetExhausted, result.Status);
                Assert.Equal(spent, result.Clocks);
                Assert.Equal(step.State.TotalClocks, run.State.TotalClocks);
                Assert.Equal(step.State.Cycle, run.State.Cycle);
                Assert.Equal(step.State.Registers, run.State.Registers);
                Assert.Equal(step.State.Opcode, run.State.Opcode);
            }
        }
    }

    private static CompiledMemoryMap Program()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        for (ushort index = 0; index < 128; index++)
        {
            memory.Write(index, 0x11);
        }

        return memory;
    }
}
