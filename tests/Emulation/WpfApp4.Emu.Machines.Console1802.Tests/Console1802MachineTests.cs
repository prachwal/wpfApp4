using System.Text;
using WpfApp4.Emu.Machines.Console1802;

namespace WpfApp4.Emu.Machines.Console1802.Tests;

public sealed class Console1802MachineTests
{
    private static (Console1802Machine Machine, List<byte> Output) Boot()
    {
        Console1802Machine machine = Console1802Machine.Create();
        List<byte> output = [];
        machine.Console.OutputByte += output.Add;
        machine.Machine.Run(100_000, CancellationToken.None);
        return (machine, output);
    }

    [Fact]
    public void PrintsBannerAfterReset() => Assert.Equal("READY\r\n", Encoding.ASCII.GetString([.. Boot().Output]));

    [Fact]
    public void EchoesInput()
    {
        (Console1802Machine machine, List<byte> output) = Boot();
        Assert.True(machine.Console.TryEnqueueInput((byte)'A'));
        machine.Machine.Run(1_000, CancellationToken.None);
        Assert.Equal((byte)'A', output[^1]);
    }

    [Fact]
    public void TranslatesCarriageReturnToCrLf()
    {
        (Console1802Machine machine, List<byte> output) = Boot();
        Assert.True(machine.Console.TryEnqueueInput((byte)'\r'));
        machine.Machine.Run(1_000, CancellationToken.None);
        Assert.Equal("\r\n"u8.ToArray(), output.TakeLast(2));
    }

    [Fact]
    public void IsDeterministic()
    {
        (Console1802Machine first, List<byte> firstOutput) = Boot();
        (Console1802Machine second, List<byte> secondOutput) = Boot();
        Assert.Equal(firstOutput, secondOutput);
        Assert.Equal(first.Machine.TotalCpuCycles, second.Machine.TotalCpuCycles);
    }

    [Fact]
    public void LoadsAndRunsBinaryProgram()
    {
        (Console1802Machine machine, List<byte> output) = Boot();
        output.Clear();
        // LDI #$FF, PHI R1, LDI #$00, PLO R1, LDI #'X', STR R1, IDL
        machine.LoadProgram(0x0200, [0xF8, 0xFF, 0xB1, 0xF8, 0x00, 0xA1, 0xF8, 0x58, 0x51, 0x00]);
        machine.Machine.Run(1_000, CancellationToken.None);
        Assert.Equal((byte)'X', Assert.Single(output));
        Assert.True(((WpfApp4.Emu.Cpu.Cdp1802.Cpu)machine.Machine.Cpu).State.IsIdle);
    }

    [Theory]
    [InlineData(0x7FFF, 2, null)]  // wystaje poza RAM
    [InlineData(0x8000, 1, null)]  // ładowanie poza RAM
    [InlineData(0x0200, 1, 0x8000)] // start poza RAM
    [InlineData(0x0000, 0x8001, null)] // większy niż RAM
    public void RejectsProgramOutsideRamWithoutTouchingMachine(int address, int length, int? start)
    {
        Console1802Machine machine = Console1802Machine.Create();
        uint pc = machine.Machine.Cpu.ProgramCounter;
        byte[] program = new byte[length];
        Array.Fill(program, (byte)0x55);

        Assert.Throws<ArgumentOutOfRangeException>(() => machine.LoadProgram((ushort)address, program, (ushort?)start));

        Assert.Equal(pc, machine.Machine.Cpu.ProgramCounter);
        Assert.Equal(0, machine.Machine.Bus.Read(0x0200));
    }

    [Fact]
    public void RejectsEmptyProgram() =>
        Assert.Throws<ArgumentException>(() => Console1802Machine.Create().LoadProgram(0x0200, []));
}
