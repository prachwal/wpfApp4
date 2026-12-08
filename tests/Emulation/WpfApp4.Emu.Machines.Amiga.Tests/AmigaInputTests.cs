using System.Text.Json;
using System.Text.Json.Nodes;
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
    public void AfterPowerUpTheKeyboardClocksSyncBitsUntilAcknowledgedThenSendsItsKeyStream()
    {
        AmigaMachine machine = PowerOn();

        Run(machine, 45 * AmigaProfile.FrameCycles); // 0.9 s: seven bits, one every 143 ms
        Assert.Equal(0, machine.Bus.CiaA.ReadRegister(13) & 0x08);
        Run(machine, 15 * AmigaProfile.FrameCycles);
        Assert.Equal(0x08, machine.Bus.CiaA.ReadRegister(13) & 0x08); // the eighth bit completes a byte
        Assert.Equal(0x00, machine.Bus.CiaA.ReadRegister(12));

        Handshake(machine);
        Assert.Equal(0xFD, Next(machine));
        Assert.Equal(0xFE, Next(machine));
        Assert.Equal(-1, Next(machine));
    }

    [Fact]
    public void KeysHeldAtPowerUpAreReportedInsideTheStream()
    {
        AmigaMachine machine = PowerOn();
        machine.Bus.Keyboard.SetKey(Escape, true);
        Run(machine, 60 * AmigaProfile.FrameCycles);
        Handshake(machine);

        Assert.Equal(0xFD, Next(machine));
        Assert.Equal(Escape, Next(machine));
        Assert.Equal(0xFE, Next(machine));
    }

    [Fact]
    public void ALostHandshakeIsRecoveredByResyncingAndRepeatingTheCode()
    {
        AmigaMachine machine = Create();
        machine.Bus.Keyboard.SetKey(Escape, true);
        Run(machine, 20 * Line);
        Assert.Equal(0x75, machine.Bus.CiaA.ReadRegister(12));
        machine.Bus.CiaA.ReadRegister(13);

        Run(machine, 75 * AmigaProfile.FrameCycles); // 143 ms of silence, then eight resync bits
        Assert.Equal(0x08, machine.Bus.CiaA.ReadRegister(13) & 0x08);
        Handshake(machine);

        Assert.Equal(0xF9, Next(machine));
        Assert.Equal(Escape, Next(machine));
        Assert.Equal(-1, Next(machine));
    }

    [Fact]
    public void AFullBufferReportsTheOverflowAfterWhatItKept()
    {
        AmigaMachine machine = Create();
        for (int i = 0; i < AmigaKeyboard.Capacity; i++)
        {
            machine.Bus.Keyboard.SetKey(Escape, true);
            machine.Bus.Keyboard.SetKey(Escape, false);
        }

        for (int i = 0; i < AmigaKeyboard.Capacity; i++) Assert.NotEqual(-1, Next(machine));
        Assert.Equal(0xFA, Next(machine));
        Assert.Equal(-1, Next(machine));
    }

    [Fact]
    public void CtrlAndBothAmigaKeysResetTheMachine()
    {
        AmigaMachine machine = Create();
        machine.Bus.WriteWordBigEndian(AmigaBus.CustomStart + 0x096, 0x8200, M68kFunctionCode.SupervisorData);
        machine.Bus.CiaA.WriteRegister(2, 0x03);

        machine.Bus.Keyboard.SetKey(0x63, true);
        machine.Bus.Keyboard.SetKey(0x66, true);
        Run(machine, Line);
        Assert.Equal(0x0200, machine.Bus.Custom.Dmacon);
        machine.Bus.Keyboard.SetKey(0x67, true);
        Run(machine, Line);

        Assert.Equal(0, machine.Bus.Custom.Dmacon);
        Assert.True(machine.Bus.OverlayEnabled);
        Assert.True(machine.Clock.TotalFrames == 0 && machine.Clock.Line <= 1);
    }

    [Fact]
    public void TheKeyboardAndAHalfShiftedByteSurviveASaveState()
    {
        AmigaMachine machine = PowerOn();
        Run(machine, 24 * AmigaProfile.FrameCycles); // a few sync bits are in the shift register
        machine.Bus.Keyboard.SetKey(Escape, true);
        string json = JsonSerializer.Serialize(machine.Capture());

        AmigaMachine restored = PowerOn();
        restored.Restore(JsonSerializer.Deserialize<AmigaMachineSnapshot>(json)!);
        Run(restored, 36 * AmigaProfile.FrameCycles); // only the remaining bits

        Assert.Equal(0x08, restored.Bus.CiaA.ReadRegister(13) & 0x08);
        Handshake(restored);
        Assert.Equal(0xFD, Next(restored));
        Assert.Equal(Escape, Next(restored));
        Assert.Equal(0xC5, Next(restored)); // the host no longer holds it
        Assert.Equal(0xFE, Next(restored));
    }

    [Fact]
    public void ASaveStateFromBeforeTheKeyboardAndSerialStateStillLoads()
    {
        AmigaMachine machine = Create();
        JsonNode json = JsonSerializer.SerializeToNode(machine.Capture())!;
        JsonObject bus = json["Bus"]!.AsObject();
        bus.Remove("Keyboard");
        foreach (string cia in new[] { "CiaA", "CiaB" }) { bus[cia]!.AsObject().Remove("Serial"); bus[cia]!.AsObject().Remove("TodStopped"); }

        AmigaMachine restored = PowerOn();
        restored.Restore(json.Deserialize<AmigaMachineSnapshot>()!);
        restored.Bus.Keyboard.SetKey(Escape, true);

        Assert.Equal(Escape, Next(restored)); // an old state had a keyboard that was already talking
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

    // A machine whose keyboard has been acknowledged and has sent its power-up stream.
    private static AmigaMachine Create()
    {
        AmigaMachine machine = PowerOn();
        Run(machine, 60 * AmigaProfile.FrameCycles);
        Handshake(machine);
        Assert.Equal(0xFD, Next(machine));
        Assert.Equal(0xFE, Next(machine));
        return machine;
    }

    private static void Handshake(AmigaMachine machine)
    {
        machine.Bus.CiaA.ReadRegister(13);
        machine.Bus.CiaA.WriteRegister(14, 0x40);
        machine.Bus.CiaA.WriteRegister(14, 0x00);
    }

    private static AmigaMachine PowerOn()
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
