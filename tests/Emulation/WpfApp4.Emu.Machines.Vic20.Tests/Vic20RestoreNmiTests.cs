using WpfApp4.Emu.Machines.Vic20;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Vic20.Tests;

/// <summary>
/// RESTORE pulls VIA1 CA1 low; the VIA1 IRQ output drives the 6502 /NMI pin (VIC-20 schematic). /NMI is edge triggered, so the
/// CPU takes one interrupt per falling edge, and no new one while the VIA flag holds the line down.
/// </summary>
public sealed class Vic20RestoreNmiTests
{
    private const ushort Via1PortA = 0x9111; // reading ORA clears the CA1 flag
    private const ushort Via1Ier = 0x911E;
    private const ushort Counter = 0x0002;

    [Fact]
    public void RestoreRaisesOneNmiPerEdgeUntilTheViaFlagIsCleared()
    {
        var built = CreateMachine();
        var bus = Assert.IsType<Vic20Bus>(built.Machine.Bus);
        var keyboard = Assert.IsType<Vic20Keyboard>(built.Devices["keyboard"]);
        built.Machine.Run(100, CancellationToken.None);
        bus.Write(Via1Ier, 0x82); // enable the CA1 interrupt

        Press(true);
        Assert.Equal(1, bus.Read(Counter)); // held down: still one interrupt
        Press(false);
        Press(true);
        Assert.Equal(1, bus.Read(Counter)); // the flag was not cleared, so /NMI never went high again

        Press(false);
        _ = bus.Read(Via1PortA);
        built.Machine.Run(100, CancellationToken.None);
        Press(true);
        Assert.Equal(2, bus.Read(Counter));

        void Press(bool pressed)
        {
            keyboard.SetRestore(pressed);
            built.Machine.Run(1_000, CancellationToken.None);
        }
    }

    [Fact]
    public void RestoreDoesNothingWhileTheCa1InterruptIsDisabled()
    {
        var built = CreateMachine();
        var bus = Assert.IsType<Vic20Bus>(built.Machine.Bus);
        built.Machine.Run(100, CancellationToken.None);

        Assert.IsType<Vic20Keyboard>(built.Devices["keyboard"]).SetRestore(true);
        built.Machine.Run(1_000, CancellationToken.None);

        Assert.Equal(0, bus.Read(Counter));
    }

    /// <summary>A synthetic KERNAL: reset runs NOPs from $E000, the NMI handler at $E200 counts in $02 and returns.</summary>
    private static BuiltMachine CreateMachine()
    {
        var kernal = Enumerable.Repeat((byte)0xEA, Vic20RomSet.KernalSize).ToArray();
        new byte[] { 0x31, 0x33, 0x35, 0x37, 0x39, 0x2B, 0x5C, 0x14 }.CopyTo(kernal, 0x100); // keyboard table the driver looks for
        for (var index = 0; index < 64; index++)
        {
            kernal[0x108 + index] = (byte)index;
            kernal[0x149 + index] = (byte)index;
        }
        kernal[0x148] = 0xFF;
        new byte[] { 0x4C, 0x00, 0xE0 }.CopyTo(kernal, 0x0FD); // $E0FD: JMP $E000, so that the table is never executed
        new byte[] { 0xE6, 0x02, 0x40 }.CopyTo(kernal, 0x200); // $E200: INC $02; RTI
        new byte[] { 0x00, 0xE2, 0x00, 0xE0 }.CopyTo(kernal, 0x1FFA); // NMI = $E200, RESET = $E000
        var built = Vic20Machine.Create(new Vic20RomSet(new byte[Vic20RomSet.BasicSize], kernal, new byte[Vic20RomSet.ChargenSize]));
        Assert.IsType<Vic20Bus>(built.Machine.Bus).Write(Counter, 0);
        return built;
    }
}
