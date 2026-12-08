using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.Amiga;

namespace WpfApp4.Emu.Machines.Amiga.Tests;

// Amiga Hardware Reference Manual: appendix G (keyboard) and chapter 8 (mouse and controller ports).
public sealed class AmigaInputTests
{
    private const int Line = AmigaProfile.CpuCyclesPerLine;
    private const int Escape = 0x45;

    [Fact]
    public void KeysArriveRotatedAndInvertedOnCiaAAndWaitForTheHandshake()
    {
        AmigaMachine machine = Create();
        machine.Bus.Keyboard.SetKey(Escape, true);
        machine.Bus.Keyboard.SetKey(Escape, false);

        Run(machine, 20 * Line);
        Assert.Equal(0x08, machine.Bus.CiaA.ReadRegister(13) & 0x08); // serial port interrupt flag
        Assert.Equal(0x75, machine.Bus.CiaA.ReadRegister(12));        // ~rol($45)

        Run(machine, 200 * Line);
        Assert.Equal(0, machine.Bus.CiaA.ReadRegister(13) & 0x08);    // nothing more until acknowledged

        machine.Bus.CiaA.WriteRegister(14, 0x40);                     // SPMODE output pulse
        machine.Bus.CiaA.WriteRegister(14, 0x00);
        Run(machine, 20 * Line);
        Assert.Equal(0x08, machine.Bus.CiaA.ReadRegister(13) & 0x08);
        Assert.Equal(0x74, machine.Bus.CiaA.ReadRegister(12));        // ~rol($C5), key up
    }

    [Fact]
    public void WithoutAHandshakeTheKeyboardGoesOnAfterItsTimeout()
    {
        AmigaMachine machine = Create();
        machine.Bus.Keyboard.SetKey(Escape, true);
        machine.Bus.Keyboard.SetKey(Escape, false);

        Run(machine, 8 * AmigaProfile.FrameCycles); // 160 ms, more than the 143 ms limit

        Assert.Equal(0x74, machine.Bus.CiaA.ReadRegister(12));
    }

    [Fact]
    public void CapsLockSendsDownWhenItsLightGoesOnAndUpWhenItGoesOff()
    {
        AmigaMachine machine = Create();

        Assert.Equal(0x62, Tap(machine, AmigaKeyboard.CapsLock));
        Assert.Equal(0xE2, Tap(machine, AmigaKeyboard.CapsLock));
    }

    [Fact]
    public void AHeldKeyIsSentOnceAndReleaseAllLetsGo()
    {
        AmigaMachine machine = Create();
        machine.Bus.Keyboard.SetKey(Escape, true);
        machine.Bus.Keyboard.SetKey(Escape, true); // host autorepeat

        Assert.Equal(Escape, Next(machine));
        Assert.Equal(-1, Next(machine));

        machine.Bus.Keyboard.ReleaseAll();
        Assert.Equal(0xC5, Next(machine));
    }

    [Fact]
    public void MouseCountersWrapAndButtonsAreActiveLow()
    {
        AmigaMachine machine = Create();

        machine.Bus.Custom.MoveMouse(-1, 2);
        Assert.Equal(0x02FF, Word(machine, 0x00A));
        machine.Bus.Custom.MoveMouse(2, -3);
        Assert.Equal(0xFF01, Word(machine, 0x00A));

        Assert.Equal(0x40, machine.Bus.CiaA.ReadRegister(0) & 0x40);
        Assert.Equal(0x0400, Word(machine, 0x016) & 0x0400);
        machine.Bus.SetMouseButtons(left: true, right: true);
        Assert.Equal(0, machine.Bus.CiaA.ReadRegister(0) & 0x40);
        Assert.Equal(0, Word(machine, 0x016) & 0x0400);
        Assert.Equal(0, Word(machine, 0x00C)); // nothing on the joystick port

        AmigaMachineSnapshot snapshot = machine.Capture();
        machine.Bus.Custom.MoveMouse(9, 9);
        machine.Restore(snapshot);
        Assert.Equal(0xFF01, Word(machine, 0x00A));
    }

    [Fact]
    public void PotgorHasNothingInItsLowByte()
    {
        // DiagROM switches the mouse off when it reads anything there.
        AmigaMachine machine = Create();
        Assert.Equal(0x5500, Word(machine, 0x016)); // data pins pulled up, no outputs enabled
        machine.Bus.WriteWordBigEndian(AmigaBus.CustomStart + 0x034, 0xFF00, M68kFunctionCode.SupervisorData);
        Assert.Equal(0xFF00, Word(machine, 0x016));
        machine.Bus.SetMouseButtons(left: false, right: true);
        Assert.Equal(0xFB00, Word(machine, 0x016));
    }

    private static AmigaMachine Create()
    {
        byte[] rom = new byte[256 * 1024];
        rom[1] = 7; rom[2] = 0xF0; rom[6] = 1;
        rom[0x100] = 0x60; rom[0x101] = 0xFE; // BRA self
        AmigaMachine machine = AmigaMachine.Create(AmigaProfile.All[0], rom);
        machine.Reset();
        return machine;
    }

    private static void Run(AmigaMachine machine, long cycles) => machine.Machine.Run(cycles, CancellationToken.None);

    private static int Word(AmigaMachine machine, uint register) =>
        machine.Bus.ReadWordBigEndian(AmigaBus.CustomStart + register, M68kFunctionCode.SupervisorData);

    // The next raw code as software decodes it (not.b, ror.b #1) with its acknowledge, or -1.
    private static int Next(AmigaMachine machine)
    {
        Run(machine, 20 * Line);
        if ((machine.Bus.CiaA.ReadRegister(13) & 0x08) == 0) return -1;
        int raw = ~machine.Bus.CiaA.ReadRegister(12) & 0xFF;
        machine.Bus.CiaA.WriteRegister(14, 0x40);
        machine.Bus.CiaA.WriteRegister(14, 0x00);
        return ((raw >> 1) | (raw << 7)) & 0xFF;
    }

    private static int Tap(AmigaMachine machine, byte code)
    {
        machine.Bus.Keyboard.SetKey(code, true);
        machine.Bus.Keyboard.SetKey(code, false);
        return Next(machine);
    }
}
