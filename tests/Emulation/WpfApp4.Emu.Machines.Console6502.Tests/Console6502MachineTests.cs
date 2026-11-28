using System.Text;
using WpfApp4.Emu.Machines.Console6502;

namespace WpfApp4.Emu.Machines.Console6502.Tests;

public sealed class Console6502MachineTests
{
    private static (Console6502Machine Machine, List<byte> Output) Boot()
    {
        Console6502Machine machine = Console6502Machine.Create();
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
        (Console6502Machine machine, List<byte> output) = Boot();
        Assert.True(machine.Console.TryEnqueueInput((byte)'A'));
        machine.Machine.Run(1_000, CancellationToken.None);
        Assert.Equal((byte)'A', output[^1]);
    }

    [Fact]
    public void TranslatesCarriageReturnToCrLf()
    {
        (Console6502Machine machine, List<byte> output) = Boot();
        Assert.True(machine.Console.TryEnqueueInput((byte)'\r'));
        machine.Machine.Run(1_000, CancellationToken.None);
        Assert.Equal("\r\n"u8.ToArray(), output.TakeLast(2));
    }

    [Fact]
    public void IsDeterministic()
    {
        (Console6502Machine first, List<byte> firstOutput) = Boot();
        (Console6502Machine second, List<byte> secondOutput) = Boot();
        Assert.Equal(firstOutput, secondOutput);
        Assert.Equal(first.Machine.TotalCpuCycles, second.Machine.TotalCpuCycles);
    }

    [Fact]
    public void LoadsAndRunsBinaryProgram()
    {
        (Console6502Machine machine, List<byte> output) = Boot();
        output.Clear();
        // LDA #'X' / STA $D000 / JMP *
        machine.LoadProgram(0x0200, [0xA9, (byte)'X', 0x8D, 0x00, 0xD0, 0x4C, 0x05, 0x02]);
        machine.Machine.Run(100, CancellationToken.None);
        Assert.Equal((byte)'X', Assert.Single(output));
        Assert.Equal(0x0205u, machine.Machine.Cpu.ProgramCounter);
    }

    [Theory]
    [InlineData(0x7FFF, 2, null)]  // wystaje poza RAM
    [InlineData(0x8000, 1, null)]  // ładowanie poza RAM
    [InlineData(0x0200, 1, 0x8000)] // start poza RAM
    [InlineData(0x0000, 0x8001, null)] // większy niż RAM
    public void RejectsProgramOutsideRamWithoutTouchingMachine(int address, int length, int? start)
    {
        Console6502Machine machine = Console6502Machine.Create();
        uint pc = machine.Machine.Cpu.ProgramCounter;
        byte[] program = new byte[length];
        Array.Fill(program, (byte)0x55);

        Assert.Throws<ArgumentOutOfRangeException>(() => machine.LoadProgram((ushort)address, program, (ushort?)start));

        Assert.Equal(pc, machine.Machine.Cpu.ProgramCounter);
        Assert.Equal(0, machine.Machine.Bus.Read(0x0200));
    }

    [Fact]
    public void RejectsEmptyProgram() =>
        Assert.Throws<ArgumentException>(() => Console6502Machine.Create().LoadProgram(0x0200, []));
}
