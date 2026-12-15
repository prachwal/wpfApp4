using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Runtime.Memory;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

public sealed class Cdp1802MonitorTests
{
    [Fact]
    public void Definition_covers_every_register_of_the_debug_contract()
    {
        var cpu = new Cpu(new MemoryMapBuilder().Ram(0, 0x10000).Build());

        var expected = cpu.Registers.ToDictionary(static r => r.Name, static r => r.Bits);
        var defined = Cdp1802Monitor.Instance.Groups.SelectMany(static g => g.Registers)
            .ToDictionary(static r => r.Name, static r => r.Bits);

        Assert.Equal(expected.Keys.Order(StringComparer.Ordinal), defined.Keys.Order(StringComparer.Ordinal));
        foreach (var (name, bits) in defined)
        {
            Assert.Equal(expected[name], bits);
        }

        Assert.Equal(0xFFFFu, Cdp1802Monitor.Instance.AddressMask);
    }

    [Fact]
    public void Monitor_registers_round_trip_through_the_debug_contract()
    {
        var cpu = new Cpu(new MemoryMapBuilder().Ram(0, 0x10000).Build());

        foreach (var register in Cdp1802Monitor.Instance.Groups.SelectMany(static g => g.Registers))
        {
            long allOnes = (1L << register.Bits) - 1;
            cpu.SetRegister(register.Name, allOnes);
            Assert.Equal(allOnes, cpu.GetRegister(register.Name));
        }
    }

    [Fact]
    public void Example_debugger_session_stops_on_breakpoint_and_follows_the_q_line()
    {
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        // SEQ; REQ; BR $0000 — toggles the Q line in a loop.
        memory.Write(0, 0x7B);
        memory.Write(1, 0x7A);
        memory.Write(2, 0x30);
        memory.Write(3, 0x00);
        var cpu = new Cpu(memory);
        IDebuggableCpu debugger = cpu;

        _ = debugger.Step(); // initialization cycle

        // The session-side stepping loop stops when the program counter reaches a breakpoint.
        var breakpoints = new HashSet<uint> { 2 };
        for (int steps = 0; !breakpoints.Contains(cpu.ProgramCounter); steps++)
        {
            Assert.True(steps < 100, "The program never reached the breakpoint.");
            _ = debugger.Step();
        }

        // SEQ ran (Q set), REQ ran (Q cleared); the run stopped before BR.
        Assert.Equal(2u, cpu.ProgramCounter);
        Assert.Equal(0, debugger.GetRegister("Q"));
        Assert.True(debugger.TotalCycles > 0);

        // Clearing breakpoints lets the loop continue; BR wraps and SEQ sets Q again.
        _ = breakpoints.Remove(2);
        _ = debugger.Step(); // BR $0000
        Assert.Equal(0u, cpu.ProgramCounter);
        _ = debugger.Step(); // SEQ
        RegisterValue q = debugger.Registers.Single(static r => r.Name == "Q");
        Assert.Equal(1, q.Value);
    }
}
