using WpfApp4.Emu.Abstractions.Serial;
using System.Text;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.C64.Cycle;
using WpfApp4.Emu.Machines.Plus4;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Plus4.Tests;

public sealed class Plus4UserPortRs232Tests
{
    private static readonly byte[] KeyboardSignature = [0x14, 0x0D, 0x5C, 0x8C, 0x85, 0x89, 0x86, 0x40];

    [Fact]
    public void AciaRegisters_MapAtFd00_DriveBusIrq_AndPeekIsSideEffectFree()
    {
        var kernal = Enumerable.Repeat((byte)0xEA, Plus4RomSet.RomSize).ToArray();
        kernal[0x0000] = 0x4C; // JMP $C000
        kernal[0x0001] = 0x00;
        kernal[0x0002] = 0xC0;
        KeyboardSignature.CopyTo(kernal, 0x2000);
        kernal[0x3FFC] = 0x00;
        kernal[0x3FFD] = 0xC0;
        var roms = new Plus4RomSet(new byte[Plus4RomSet.RomSize], kernal);
        var built = Plus4Machine.Create(roms);
        built.Machine.Reset();
        var bus = (Plus4Bus)built.Machine.Bus;
        var acia = (WpfApp4.Emu.Devices.MosTechnology.Mos6551)built.Devices["serial-line"];
        var endpoint = (SerialHostEndpoint)built.Devices["rs232"];

        // Configure 6551 ACIA at $FD00-$FD03: 9600 8N1 ($1E), DTR+RX IRQ enabled ($09).
        bus.Write(0xFD03, 0x1E);
        bus.Write(0xFD02, 0x09);
        Assert.Equal(0x1E, bus.Read(0xFD03));
        Assert.Equal(0xFF, bus.Peek(0xFD01)); // Peek must not acknowledge ACIA status/IRQ

        Assert.True(endpoint.TryEnqueueInput(0x5A));
        built.Machine.Run(20_000, CancellationToken.None);

        Assert.True(bus.Irq, $"Acia.Irq={acia.Irq} Status={acia.Peek(1):X2} PC={built.Machine.Cpu.ProgramCounter:X4} Cycles={built.Machine.TotalCpuCycles}");
        Assert.NotEqual(0, bus.Read(0xFD01) & 0x88); // IRQ + RDRF
        Assert.Equal(0x5A, bus.Read(0xFD00));
        Assert.False(bus.Irq);
    }

    [Trait("Category", "Slow")]
    [Plus4RomFact]
    public void BasicPrintSendsByteThrough6551EndpointAnd6529MapsAtFd10()
    {
        var directory = Plus4TestFiles.RomDirectory()!;
        var built = Plus4Machine.Create(new Plus4RomSet(
            File.ReadAllBytes(Path.Combine(directory, "plus4-basic.318006-01.bin")),
            File.ReadAllBytes(Path.Combine(directory, "plus4-kernal.318005-05.bin"))));
        var machine = built.Machine;
        var keyboard = (Plus4Keyboard)built.Devices["keyboard"];
        var endpoint = (SerialHostEndpoint)built.Devices["rs232"];
        var port = Assert.IsAssignableFrom<IUserPort>(built.Devices["userport"]);
        var bus = (Plus4Bus)machine.Bus;
        var output = new List<byte>();
        endpoint.OutputByte += output.Add;

        port.SetPortBInput(0xFE);
        Assert.Equal(0xFE, bus.Read(0xFD12));
        bus.Write(0xFD1F, 0xFD);
        Assert.Equal(0xFC, bus.Read(0xFD10));

        machine.Run(3_000_000, CancellationToken.None);
        Type(machine, keyboard, "OPEN 5,2,0,CHR$(22)+CHR$(5)\r");
        machine.Run(300_000, CancellationToken.None);
        Type(machine, keyboard, "PRINT#5,\"A\"\r");
        machine.Run(1_000_000, CancellationToken.None);

        Assert.True(output.Contains((byte)'A'),
            $"PC={machine.Cpu.ProgramCounter:X4} control={bus.Read(0xFD03):X2} status={bus.Read(0xFD01):X2} data={bus.Read(0xFD00):X2} screen={Screen(bus)}");

        Assert.True(endpoint.TryEnqueueInput((byte)'B'));
        Type(machine, keyboard, "GET#5,A$\r");
        machine.Run(1_000_000, CancellationToken.None);
        Type(machine, keyboard, "PRINT A$\r");
        machine.Run(500_000, CancellationToken.None);
        Assert.Contains("B", Screen(bus));
    }

    private static void Type(Machine machine, Plus4Keyboard keyboard, string text)
    {
        foreach (var value in Encoding.ASCII.GetBytes(text))
        {
            while (!keyboard.TryEnqueueInput(value)) machine.Run(20_000, CancellationToken.None);
            machine.Run(120_000, CancellationToken.None);
        }
    }

    private static string Screen(Plus4Bus bus)
    {
        var cells = bus.TextCells.ToArray();
        return string.Join('|', Enumerable.Range(0, bus.Rows)
            .Select(row => new string(cells.AsSpan(row * bus.Columns, bus.Columns)
                .ToArray().Select(static cell => cell switch
                {
                    0 => '@',
                    >= 1 and <= 26 => (char)('A' + cell - 1),
                    >= 32 and <= 63 => (char)cell,
                    _ => '.'
                }).ToArray()).TrimEnd()));
    }
}
