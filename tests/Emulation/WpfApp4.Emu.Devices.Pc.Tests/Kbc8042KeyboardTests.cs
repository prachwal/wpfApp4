using WpfApp4.Emu.Devices.Pc;

namespace WpfApp4.Emu.Tests.Devices;

public sealed class Kbc8042KeyboardTests
{
    [Fact]
    public void F11AndF12_ShouldTranslateToSet1_ForBiosBootMenu()
    {
        // Bochs BIOS czeka na F12 (set 1: 58h) przy "Press F12 for boot menu"; bez wpisu w tablicy klawisz był odrzucany.
        var kbc = NewTranslatedKbc();
        Assert.True(kbc.TrySendKey(0x07, pressed: true));
        Assert.True(kbc.TrySendKey(0x07, pressed: false));
        Assert.True(kbc.TrySendKey(0x78, pressed: true));
        Assert.Equal([0x58, 0xD8, 0x57], Drain(kbc));
    }

    [Fact]
    public void Set2MakeBreak_ShouldTranslateToSet1WhenCommandBitSixIsEnabled()
    {
        var kbc = NewTranslatedKbc();
        Assert.True(kbc.TrySendKey(0x1C, pressed: true));
        Assert.True(kbc.TrySendKey(0x1C, pressed: false));
        Assert.Equal([0x1E, 0x9E], Drain(kbc));
    }

    [Fact]
    public void ExtendedMakeBreak_ShouldPreservePrefixAndTranslateCodes()
    {
        var kbc = NewTranslatedKbc();
        Assert.True(kbc.TrySendKey(0x75, pressed: true, extended: true));
        Assert.True(kbc.TrySendKey(0x75, pressed: false, extended: true));
        Assert.Equal([0xE0, 0x48, 0xE0, 0xC8], Drain(kbc));
    }

    [Fact]
    public void KeyboardCommands_ShouldAcknowledgeLedScanSetAndTypematic()
    {
        var kbc = NewKbc();
        SendKeyboardCommand(kbc, 0xED);
        Write(kbc, 0x07);
        Assert.Equal([0xFA, 0xFA], Drain(kbc));
        Assert.Equal(7, kbc.LedState);

        SendKeyboardCommand(kbc, 0xF3);
        Write(kbc, 0x05);
        Assert.Equal([0xFA, 0xFA], Drain(kbc));
        Assert.Equal(5, kbc.Typematic);

        SendKeyboardCommand(kbc, 0xF0);
        Write(kbc, 0x01);
        Assert.Equal([0xFA, 0xFA], Drain(kbc));
        Assert.Equal(1, kbc.KeyboardScanSet);
        Assert.False(kbc.TrySendKey(0x1C, true));
    }

    [Fact]
    public void ResetCommand_ShouldReturnAckAndBatAndRestoreDefaults()
    {
        var kbc = NewKbc();
        SendKeyboardCommand(kbc, 0xED);
        Write(kbc, 0x04);
        Drain(kbc);
        SendKeyboardCommand(kbc, 0xFF);
        Assert.Empty(Drain(kbc));
        kbc.Advance(2_000);
        Assert.Equal([0xFA], Drain(kbc));
        kbc.Advance(3_000_000);
        Assert.Equal([0xAA], Drain(kbc));
        Assert.Equal(0, kbc.LedState);
        Assert.Equal(2, kbc.KeyboardScanSet);
    }

    [Fact]
    public void SelfDiagnosticCommand_ShouldReturnBatCode()
    {
        var kbc = NewKbc();
        SendKeyboardCommand(kbc, 0xFD);
        Assert.Equal([0xAA], Drain(kbc));
    }

    [Fact]
    public void ControllerSelfTest_ShouldReturnOnlyControllerResult()
    {
        var kbc = NewKbc();
        kbc.Out(0x64, 0xAA);
        Assert.Equal(0, kbc.BufferedOutputCount);
        kbc.Advance(60_000);
        Assert.Equal([0x55], Drain(kbc));
        Assert.Equal((byte)0x70, kbc.CommandByte);
        Assert.True(kbc.A20Enabled);
        Assert.True(kbc.KeyboardDisabled);
    }

    [Fact]
    public void Startup_ShouldReportKeyboardBat()
    {
        var kbc = new Kbc8042();
        Assert.Equal([0xAA], Drain(kbc));
    }

    // Regresja 304: bit 4 statusu to "klawiatura niezablokowana" (P1.7), a nie bit wyłączenia interfejsu.
    [Fact]
    public void Status_KeyboardInhibitBit_ShouldNotFollowDisableCommand()
    {
        var kbc = NewKbc();
        Assert.Equal(0x10, kbc.In(0x64) & 0x10);
        kbc.Out(0x64, 0xAD);
        Assert.Equal(0x10, kbc.In(0x64) & 0x10);
        kbc.Out(0x64, 0xAE);
        Assert.Equal(0x10, kbc.In(0x64) & 0x10);
    }

    // Test wejść (E0h) przy wyłączonym interfejsie: linia zegara klawiatury trzymana w 0, więc BIOS nie zgłasza błędu zegara.
    [Fact]
    public void ReadTestInputs_ShouldReportClockLowWhileKeyboardDisabled()
    {
        var kbc = NewKbc();
        kbc.Out(0x64, 0xAD);
        kbc.Out(0x64, 0xE0);
        Assert.Equal([0x02], Drain(kbc));
        kbc.Out(0x64, 0xAE);
        kbc.Out(0x64, 0xE0);
        Assert.Equal([0x03], Drain(kbc));
    }

    [Fact]
    public void InterfaceTest_ShouldReturnZeroWhenLinesAreOk()
    {
        var kbc = NewKbc();
        kbc.Out(0x64, 0xAB);
        Assert.Equal([0x00], Drain(kbc));
    }

    // Reset systemowy (impuls FEh) daje dokładnie jeden bajt BAT; kolejne resety nie piętrzą AAh w buforze.
    [Fact]
    public void SystemReset_ShouldQueueSingleKeyboardBat()
    {
        var kbc = NewKbc();
        kbc.SignalKeyboardBat();
        kbc.SignalKeyboardBat();
        Assert.Equal([0xAA], Drain(kbc));
    }

    // Linia IRQ1 jest poziomowa: odczyt bufora zdejmuje żądanie przerwania.
    [Fact]
    public void OutputRead_ShouldClearIrq1WhenBufferEmpties()
    {
        var raised = 0;
        var cleared = 0;
        var kbc = new Kbc8042(() => raised++, () => cleared++);
        SetCommandByte(kbc, 0x01);
        kbc.SignalKeyboardBat();
        Assert.Equal(1, raised);
        Assert.Equal(0xAA, kbc.In(0x60));
        Assert.Equal(1, cleared);
    }

    [Fact]
    public void KeyOutput_ShouldUseIrq1AndRejectOverflowAtomically()
    {
        var irqCount = 0;
        var kbc = NewKbc(() => irqCount++);
        SetCommandByte(kbc, 0x01);
        Assert.True(kbc.TrySendKey(0x1C, true));
        Assert.Equal(1, irqCount);
        Assert.Equal(0x1C, kbc.In(0x60));
        Assert.Equal(0, kbc.BufferedOutputCount);

        for (var i = 0; i < 8; i++) Assert.True(kbc.TrySendKey(0x1C, true));
        for (var i = 0; i < 4; i++) Assert.True(kbc.TrySendKey(0x1C, false));
        Assert.Equal(16, kbc.BufferedOutputCount);
        Assert.False(kbc.TrySendKey(0x1C, false));
    }

    // Regresja z AT: bajt wysłany, gdy w kolejce czekają inne, nie wyprzedza ich (BIOS dostawał kody klawiszy w złej kolejności).
    [Fact]
    public void KeyOutput_ShouldKeepOrderWhileEarlierBytesWait()
    {
        var kbc = NewKbc();
        SetCommandByte(kbc, 0x01);
        Assert.True(kbc.TrySendKey(0x1C, true));
        Assert.True(kbc.TrySendKey(0x1D, true));
        Assert.True(kbc.TrySendKey(0x1E, true));
        Assert.Equal([0x1C, 0x1D, 0x1E], Drain(kbc));
    }

    private static Kbc8042 NewTranslatedKbc()
    {
        var kbc = NewKbc();
        SetCommandByte(kbc, 0x41);
        return kbc;
    }

    [Fact]
    public void AuxPort_ShouldAnswerMouseCommandsWithAckAndFlagAuxData()
    {
        // BIOS Bochs (INT 15h/C2h) czeka na bajty z portu pomocniczego: reset myszy to FA AA 00, każdy bajt z bitem AUXB (20h) w statusie.
        var kbc = NewKbc();
        SetCommandByte(kbc, 0x61); // jak BIOS: zegar myszy wyłączony przed poleceniem
        kbc.Out(0x64, 0xD4);
        kbc.Out(0x60, 0xFF);
        var values = new List<byte>();
        while ((kbc.In(0x64) & 1) != 0)
        {
            Assert.NotEqual(0, kbc.In(0x64) & 0x20);
            values.Add(kbc.In(0x60));
            kbc.Advance(10_000);
        }
        Assert.Equal([0xFA, 0xAA, 0x00], values);

        kbc.Out(0x64, 0xD4);
        kbc.Out(0x60, 0xF3);
        kbc.Out(0x64, 0xD4);
        kbc.Out(0x60, 0x64);
        Assert.Equal(0xFA, kbc.In(0x60));
        kbc.Advance(10_000);
        Assert.Equal(0xFA, kbc.In(0x60));
    }

    [Fact]
    public void Ps2Mouse_ReturnsFalseWhenUnattachedOrDisabled_AndDoesNotQueueMotion()
    {
        var kbc = NewKbc();
        Assert.False(kbc.IsMouseReporting);
        Assert.False(kbc.TryMoveMouse(10, 5, 1));
        kbc.Advance(10_000);
        Assert.Empty(Drain(kbc));

        kbc.MouseAttached = true;
        Assert.False(kbc.IsMouseReporting);
        Assert.False(kbc.TryMoveMouse(10, 5, 1));
        kbc.Advance(10_000);
        Assert.Empty(Drain(kbc));

        kbc.Out(0x64, 0xD4);
        kbc.Out(0x60, 0xF4);
        Assert.True(kbc.IsMouseReporting);
        Assert.Equal([0xFA], Drain(kbc));

        kbc.Out(0x64, 0xD4);
        kbc.Out(0x60, 0xF5);
        Assert.False(kbc.IsMouseReporting);
        Assert.Equal([0xFA], Drain(kbc));
        Assert.False(kbc.TryMoveMouse(1, 1, 0));
    }

    [Fact]
    public void Ps2Mouse_TryMoveMouseAndAdvance_DeliversPacketWithSignsButtonsAndIrq12()
    {
        var irq12Raised = 0;
        var irq12Cleared = 0;
        var kbc = new Kbc8042(requestIrq12: () => irq12Raised++, clearIrq12: () => irq12Cleared++);
        Drain(kbc);
        SetCommandByte(kbc, 0x03);
        kbc.MouseAttached = true;

        kbc.Out(0x64, 0xD4);
        kbc.Out(0x60, 0xF4);
        Assert.Equal([0xFA], Drain(kbc));
        irq12Raised = 0;
        irq12Cleared = 0;

        Assert.True(kbc.TryMoveMouse(-5, 7, 0b101));
        Assert.Equal(0, kbc.In(0x64) & 1);
        Assert.Equal(0, irq12Raised);

        kbc.Advance(1);
        Assert.Equal(1, irq12Raised);

        var packet = new List<byte>();
        while ((kbc.In(0x64) & 1) != 0)
        {
            Assert.NotEqual(0, kbc.In(0x64) & 0x20);
            packet.Add(kbc.In(0x60));
            kbc.Advance(1);
        }

        Assert.Equal([0x3D, 0xFB, 0xF9], packet);
        Assert.Equal(3, irq12Raised);
        Assert.Equal(3, irq12Cleared);
    }

    [Fact]
    public void Ps2Mouse_MultipleQueuedMovesBeforeAdvance_AccumulateIntoPacket()
    {
        var kbc = NewKbc();
        kbc.MouseAttached = true;
        kbc.Out(0x64, 0xD4);
        kbc.Out(0x60, 0xF4);
        Assert.Equal([0xFA], Drain(kbc));

        Assert.True(kbc.TryMoveMouse(3, 4, 1));
        Assert.True(kbc.TryMoveMouse(5, -1, 2));
        Assert.True(kbc.TryMoveMouse(-2, 1, 4));
        Assert.Equal(0, kbc.In(0x64) & 1);

        kbc.Advance(1);
        Assert.Equal([0x2C, 0x06, 0xFC], Drain(kbc));
    }

    [Fact]
    public void Ps2Mouse_RemoteMode_ReadDataDrainsLatestHostMotion()
    {
        var kbc = NewKbc();
        kbc.MouseAttached = true;
        kbc.Out(0x64, 0xD4);
        kbc.Out(0x60, 0xF0);
        Assert.True(kbc.IsMouseReporting);
        Assert.Equal([0xFA], Drain(kbc));

        Assert.True(kbc.TryMoveMouse(4, -3, 1));
        kbc.Advance(10_000);
        Assert.Empty(Drain(kbc));

        Assert.True(kbc.TryMoveMouse(2, 1, 2));
        kbc.Out(0x64, 0xD4);
        kbc.Out(0x60, 0xEB);
        Assert.Equal([0xFA, 0x0A, 0x06, 0x02], Drain(kbc));
    }

    [Fact]
    public void Ps2Mouse_Reset_ClearsPendingHostMotion()
    {
        var kbc = NewKbc();
        kbc.MouseAttached = true;
        kbc.Out(0x64, 0xD4);
        kbc.Out(0x60, 0xF4);
        Assert.Equal([0xFA], Drain(kbc));

        Assert.True(kbc.TryMoveMouse(10, 10, 1));
        kbc.Reset();
        Drain(kbc);

        kbc.Out(0x64, 0xD4);
        kbc.Out(0x60, 0xF4);
        Assert.Equal([0xFA], Drain(kbc));
        kbc.Advance(10_000);
        Assert.Empty(Drain(kbc));
    }

    private static Kbc8042 NewKbc(Action? requestIrq1 = null)
    {
        var kbc = new Kbc8042(requestIrq1);
        Drain(kbc);
        return kbc;
    }

    private static void SetCommandByte(Kbc8042 kbc, byte value) { kbc.Out(0x64, 0x60); kbc.Out(0x60, value); }
    private static void SendKeyboardCommand(Kbc8042 kbc, byte command) => Write(kbc, command);
    private static void Write(Kbc8042 kbc, byte value) => kbc.Out(0x60, value);
    private static byte[] Drain(Kbc8042 kbc)
    {
        var values = new List<byte>();
        // kolejne bajty wchodzą do bufora po odstępie (jak z klawiatury), więc czas musi płynąć między odczytami
        while ((kbc.In(0x64) & 1) != 0)
        {
            values.Add(kbc.In(0x60));
            kbc.Advance(10_000);
        }
        return values.ToArray();
    }
}
