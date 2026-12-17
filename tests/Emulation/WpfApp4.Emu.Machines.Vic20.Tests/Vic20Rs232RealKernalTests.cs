using WpfApp4.Emu.Abstractions.Serial;
using System.Text;
using System.Globalization;
using WpfApp4.Emu.Machines.C64.Cycle;
using WpfApp4.Emu.Machines.Vic20;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Machines.Vic20.Tests;

public sealed class Vic20Rs232RealKernalTests
{
    [Trait("Category", "Slow")]
    [Vic20RomFact]
    public void BasicPrintSendsByteThroughHostEndpoint()
    {
        var directory = Vic20MachineTests.RomDirectory()!;
        var built = Vic20Machine.Create(new Vic20RomSet(
            File.ReadAllBytes(Path.Combine(directory, "vic20-basic.901486-01.bin")),
            File.ReadAllBytes(Path.Combine(directory, "vic20-kernal.901486-07.bin")),
            File.ReadAllBytes(Path.Combine(directory, "vic20-characters.901460-03.bin"))));
        var keyboard = (Vic20Keyboard)built.Devices["keyboard"];
        var endpoint = (SerialHostEndpoint)built.Devices["rs232"];
        var output = new List<byte>();
        endpoint.OutputByte += output.Add;

        built.Machine.Run(3_000_000, CancellationToken.None);
        Type(built.Machine, keyboard, "OPEN 2,2,0,CHR$(8)\r");
        built.Machine.Run(300_000, CancellationToken.None);
        Type(built.Machine, keyboard, "PRINT#2,\"A\"\r");
        built.Machine.Run(1_000_000, CancellationToken.None);

        var bus = (Vic20Bus)built.Machine.Bus;
        var display = bus;
        var screenCells = display.TextCells.ToArray();
        Assert.True(output.Contains((byte)'A'),
            $"PC={built.Machine.Cpu.ProgramCounter:X4} baud={bus.Read(0x0293):X2} bit={bus.Read(0x0299):X2}{bus.Read(0x029A):X2} status={bus.Read(0x0297):X2} CB2={bus.Via1.Cb2} IFR={bus.Via1.Peek(13):X2} screen={string.Join(' ', screenCells.AsSpan(0, Math.Min(120, screenCells.Length)).ToArray().Select(static cell => cell.ToString("X2", CultureInfo.InvariantCulture)))}");
    }

    private static void Type(Machine machine, Vic20Keyboard keyboard, string text)
    {
        foreach (var value in Encoding.ASCII.GetBytes(text))
        {
            while (!keyboard.TryEnqueueInput(value)) machine.Run(20_000, CancellationToken.None);
            machine.Run(120_000, CancellationToken.None);
        }
    }
}
