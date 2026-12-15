using System.Text;
using WpfApp4.Emu.Machines.Console1802;

namespace WpfApp4.Emu.Machines.Console1802.Tests;

/// <summary>
/// Runs programs assembled by tools/cdp1802/asm1802.py from the fixtures/asm sources.
/// Regenerate the .bin files with: python tools/cdp1802/asm1802.py fixtures/asm/&lt;name&gt;.a90 -o fixtures/asm/&lt;name&gt;.bin
/// </summary>
public sealed class AssemblerProgramTests
{
    private static byte[] Fixture(string name) =>
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "fixtures", "asm", name));

    [Fact]
    public void Blink_program_toggles_the_q_line()
    {
        Console1802Machine machine = Console1802Machine.Create();
        machine.LoadProgram(0x0000, Fixture("blink-q.bin"));
        bool sawSet = false;
        bool sawClear = false;
        for (int i = 0; i < 600; i++)
        {
            _ = machine.Machine.RunInstruction();
            bool q = ((WpfApp4.Emu.Cpu.Cdp1802.Cpu)machine.Machine.Cpu).State.Q;
            sawSet |= q;
            sawClear |= !q;
        }

        Assert.True(sawSet, "The Q line was never set.");
        Assert.True(sawClear, "The Q line never cleared.");
    }

    [Fact]
    public void Count_program_increments_the_byte_at_1000()
    {
        Console1802Machine machine = Console1802Machine.Create();
        machine.LoadProgram(0x0000, Fixture("count.bin"));
        // Setup takes four instructions (LDI, PHI, LDI, PLO); the loop body (LDN, ADI, STR, BR) takes four more.
        for (int i = 0; i < 404; i++)
        {
            _ = machine.Machine.RunInstruction();
        }

        Assert.Equal(100, machine.Machine.Bus.Read(0x1000));
    }

    [Fact]
    public void Hello_program_prints_its_message_to_the_console_port()
    {
        Console1802Machine machine = Console1802Machine.Create();
        List<byte> output = [];
        machine.Console.OutputByte += output.Add;
        machine.LoadProgram(0x0000, Fixture("hello.bin"));
        for (int i = 0; i < 500; i++)
        {
            _ = machine.Machine.RunInstruction();
        }

        Assert.Equal("HELLO 1802", Encoding.ASCII.GetString([.. output]));
    }

    [Fact]
    public void Fibonacci_program_writes_the_first_twelve_numbers()
    {
        Console1802Machine machine = Console1802Machine.Create();
        machine.LoadProgram(0x0000, Fixture("fib.bin"));
        // 15 setup instructions + 7 per loop iteration x 10 + the final IDL.
        for (int i = 0; i < 90; i++)
        {
            _ = machine.Machine.RunInstruction();
        }

        byte[] expected = [0, 1, 1, 2, 3, 5, 8, 13, 21, 34, 55, 89];
        byte[] actual = new byte[expected.Length];
        for (int i = 0; i < expected.Length; i++)
        {
            actual[i] = machine.Machine.Bus.Read((uint)(0x1000 + i));
        }

        Assert.Equal(expected, actual);
        Assert.True(((WpfApp4.Emu.Cpu.Cdp1802.Cpu)machine.Machine.Cpu).State.IsIdle);
    }
}
