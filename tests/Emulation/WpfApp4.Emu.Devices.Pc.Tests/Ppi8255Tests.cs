using WpfApp4.Emu.Abstractions.Chips;

namespace WpfApp4.Emu.Tests.Devices;

public sealed class Ppi8255Tests
{
    [Fact]
    public void GenericMode_ShouldReadExternalInputs_OnInputPorts()
    {
        var ppi = new Ppi8255();
        ppi.PortAInput = 0x12;
        ppi.PortBInput = 0x34;
        ppi.Out(3, 0x9B);
        ppi.In(0).Should().Be(0x12);
        ppi.In(1).Should().Be(0x34);
    }

    [Fact]
    public void Bsr_ShouldNotChangeControlWord()
    {
        var ppi = new Ppi8255();
        ppi.Out(3, 0x80);
        ppi.Out(3, 0x05);
        ppi.In(3).Should().Be(0x80);
    }

    [Fact]
    public void Ibm5150Switches_ShouldDescribeInstalledRamAndCgaWithoutFloppy()
    {
        var ppi = new Ppi8255(ibm5150: true);
        ppi.Out(0x63, 0x99);
        ppi.Out(0x61, 0x84);

        ppi.In(0x60).Should().Be(0x2C);
        (ppi.In(0x62) & 0xCF).Should().Be(2); // SW2 low nibble, no parity errors.
        ppi.Out(0x61, 0x80);
        (ppi.In(0x62) & 0xCF).Should().Be(1); // SW2 high bit: 18 * 32 KiB expansion.
    }

    [Fact]
    public void XtSwitches_ShouldExposeSw1NibblesOnPortCWhenSelected()
    {
        var ppi = new Ppi8255(ibm5150: true, xtSwitches: true) { Sw1 = 0x2D };
        ppi.Out(0x63, 0x99);
        ppi.Out(0x61, 0x80);
        (ppi.In(0x62) & 0x0F).Should().Be(0x0D);
        ppi.Out(0x61, 0x88);
        (ppi.In(0x62) & 0x0F).Should().Be(0x02);
    }

    [Fact]
    public void XtKeyboard_ShouldLatchUntilPortBBitSevenClearsIt()
    {
        var ppi = new Ppi8255(ibm5150: true, xtSwitches: true);
        var interrupts = 0;
        ppi.ScanCodeConsumed += () => interrupts++;
        ppi.Out(0x63, 0x99);
        ppi.Out(0x61, 0x40);
        Assert.True(ppi.TryEnqueueKeyScanCodes([0x1E, 0x9E]));
        Assert.Equal(1, interrupts);
        Assert.Equal(0x1E, ppi.In(0x60));
        Assert.Equal(0x1E, ppi.In(0x60));
        ppi.Out(0x61, 0xC0);
        Assert.Equal(0, ppi.In(0x60));
        ppi.Out(0x61, 0x40);
        ppi.Advance(Ppi8255.KeyboardInterval);
        Assert.Equal(2, interrupts);
        Assert.Equal(0x9E, ppi.In(0x60));
        ppi.Out(0x61, 0xC0);
        ppi.Out(0x61, 0x40);
        Assert.Equal(0, ppi.In(0x60));
    }

    [Fact]
    public void XtKeyboard_ClockLow_ShouldDeferNewScanWithoutLosingLatchedData()
    {
        var ppi = new Ppi8255(ibm5150: true, xtSwitches: true);
        var interrupts = 0;
        ppi.ScanCodeConsumed += () => interrupts++;
        ppi.Out(0x63, 0x99);
        ppi.Out(0x61, 0x00);
        Assert.True(ppi.TryEnqueueKeyScanCodes([0x1E, 0x9E]));
        Assert.Equal(0, interrupts);
        Assert.Equal(0, ppi.In(0x60));
        ppi.Out(0x61, 0x40);
        Assert.Equal(1, interrupts);
        Assert.Equal(0x1E, ppi.In(0x60));
        ppi.Out(0x61, 0x00);
        Assert.Equal(0x1E, ppi.In(0x60));
        ppi.Out(0x61, 0x80);
        ppi.Advance(Ppi8255.KeyboardInterval);
        ppi.Out(0x61, 0x00);
        Assert.Equal(1, interrupts);
        ppi.Out(0x61, 0x40);
        Assert.Equal(2, interrupts);
        Assert.Equal(0x9E, ppi.In(0x60));
    }

    [Fact]
    public void XtKeyboard_Restore_ShouldPreserveLatchWhileClockIsInhibited()
    {
        var original = new Ppi8255(ibm5150: true, xtSwitches: true);
        original.Out(0x63, 0x99);
        original.Out(0x61, 0x40);
        Assert.True(original.TryEnqueueKeyScanCodes([0x1E, 0x9E]));
        original.Out(0x61, 0);
        var restored = new Ppi8255(ibm5150: true, xtSwitches: true);
        restored.RestoreState(original.CaptureState());
        var interrupts = 0;
        restored.ScanCodeConsumed += () => interrupts++;
        Assert.Equal(0x1E, restored.In(0x60));
        restored.Out(0x61, 0x80);
        restored.Advance(Ppi8255.KeyboardInterval);
        restored.Out(0x61, 0);
        Assert.Equal(0, interrupts);
        restored.Out(0x61, 0x40);
        Assert.Equal(1, interrupts);
        Assert.Equal(0x9E, restored.In(0x60));
    }

    [Fact]
    public void PcKeyboard_ShouldKeepSwitchSelectionSeparateFromTheLatch()
    {
        var ppi = new Ppi8255(ibm5150: true) { Sw1 = 0x2D };
        var interrupts = 0;
        ppi.ScanCodeConsumed += () => interrupts++;
        ppi.Out(0x63, 0x99);
        ppi.Out(0x61, 0x40);
        Assert.True(ppi.TryEnqueueKeyScanCodes([0x1E]));
        Assert.Equal(0x1E, ppi.In(0x60));
        Assert.Equal(0x1E, ppi.In(0x60));
        ppi.Out(0x61, 0xC0);
        Assert.Equal(0x2D, ppi.In(0x60));
        ppi.Out(0x61, 0x40);
        Assert.Equal(0, ppi.In(0x60));
        Assert.Equal(1, interrupts);
    }

    [Fact]
    public void IbmKeyboard_ShouldSignalSelfTestAfterClockHeldLowAndInterfaceEnabled()
    {
        var ppi = new Ppi8255(ibm5150: true);
        var resets = 0;
        ppi.KeyboardResetCompleted += () => resets++;
        ppi.Out(0x63, 0x99);
        ppi.Out(0x61, 0);
        ppi.Advance(100_000);
        ppi.Out(0x61, 0xC0); // Release clock with interface still disabled.
        resets.Should().Be(0);

        ppi.Out(0x61, 0x40);

        resets.Should().Be(1);
        ppi.In(0x60).Should().Be(0xAA);
        ppi.In(0x60).Should().Be(0xAA);
        ppi.Out(0x61, 0xC0);
        ppi.Out(0x61, 0x40);
        ppi.In(0x60).Should().Be(0);
        ppi.Out(0x61, 0xC0); // Normal scan-code acknowledgement must not reset the keyboard.
        ppi.Out(0x61, 0x40);
        resets.Should().Be(1);
    }

    [Fact]
    public void ReadPortA_ShouldReturnEnqueuedKeyboardScanCode()
    {
        var ppi = new Ppi8255();
        ppi.TryEnqueueKeyScanCodes([0x1E]).Should().BeTrue();

        ppi.In(0x60).Should().Be(0x1E);
        ppi.In(0x60).Should().Be(0xFF);
    }

    [Fact]
    public void TryEnqueueKeyScanCodes_ShouldRejectWholeSequence_WhenCapacityIsInsufficient()
    {
        var ppi = new Ppi8255();
        var scanCodes = new byte[Ppi8255.KeyboardScanCodeCapacity - 1];
        ppi.TryEnqueueKeyScanCodes(scanCodes).Should().BeTrue();
        ppi.AvailableScanCodeCapacity.Should().Be(1);

        ppi.TryEnqueueKeyScanCodes([0x2A, 0x1E]).Should().BeFalse();
        ppi.AvailableScanCodeCapacity.Should().Be(1);
        ppi.TryEnqueueKeyScanCodes([0x1E]).Should().BeTrue();
        ppi.AvailableScanCodeCapacity.Should().Be(0);
    }

    [Fact]
    public void ReadConfiguredOutputPort_ShouldReturnWrittenValue()
    {
        var ppi = new Ppi8255();
        ppi.Out(0x63, 0x80);
        ppi.Out(0x60, 0xA5);

        ppi.In(0x60).Should().Be(0xA5);
    }

    [Fact]
    public void ReadConfiguredInputPort_ShouldReturnHighWhenNoExternalInputIsModeled()
    {
        var ppi = new Ppi8255();
        ppi.Out(0x63, 0x9B);

        ppi.In(0x61).Should().Be(0xFF);
    }

    [Fact]
    public void PortBOutput_ShouldDriveTimer2GateBit()
    {
        var ppi = new Ppi8255();
        var gateTransitions = new List<bool>();
        ppi.Timer2GateChanged += gateTransitions.Add;
        ppi.Out(0x63, 0x99); // Port B output; reset output latch drives gate low
        ppi.Out(0x61, 0x03);
        ppi.Out(0x61, 0x02);

        gateTransitions.Should().Equal(false, true, false);
    }

    [Fact]
    public void PortBInputAndReset_ShouldReleaseTimer2GateHigh()
    {
        var ppi = new Ppi8255();
        var gateTransitions = new List<bool>();
        ppi.Timer2GateChanged += gateTransitions.Add;

        ppi.Out(0x63, 0x99);
        ppi.Out(0x63, 0x9B);
        ppi.Out(0x63, 0x99);
        ppi.Reset();

        ppi.In(0x61).Should().Be(0xFF);
        gateTransitions.Should().Equal(false, true, false, true);
    }

    [Fact]
    public void PortCInput_ShouldExposeExternalTimer2OutputOnPc5()
    {
        var ppi = new Ppi8255();
        ppi.Out(0x63, 0x99); // PC5 is an input in IBM's mode word.

        ppi.SetPortCInput(5, false);
        (ppi.In(0x62) & 0x20).Should().Be(0);
        ppi.SetPortCInput(5, true);
        (ppi.In(0x62) & 0x20).Should().Be(0x20);
    }

    [Fact]
    public void Mode1InputA_ShouldSetIbfOnStrobeAndClearOnRead()
    {
        var ppi = new Ppi8255 { PortAInput = 0x5A };
        ppi.Out(3, 0xB0); // grupa A: tryb 1, port A wejście
        ppi.Out(3, 0x09); // BSR PC4 = 1: INTE_A (wejście)

        ppi.SetStrobeA(false);
        (ppi.In(2) & 0x20).Should().Be(0x20); // IBF
        ppi.SetStrobeA(true);
        (ppi.In(2) & 0x08).Should().Be(0x08); // INTR po STB↑ przy IBF i INTE

        ppi.In(0).Should().Be(0x5A);
        (ppi.In(2) & 0x28).Should().Be(0); // odczyt kasuje IBF i INTR
    }

    [Fact]
    public void Mode1OutputA_ShouldClearObfOnWriteAndSetIntrOnAck()
    {
        var ppi = new Ppi8255();
        ppi.Out(3, 0xA0); // grupa A: tryb 1, port A wyjście
        ppi.Out(3, 0x0D); // BSR PC6 = 1: INTE_A (wyjście)

        ppi.Out(0, 0xA5);
        (ppi.In(2) & 0x80).Should().Be(0); // OBF# = 0 po zapisie
        ppi.SetAckA(false);
        ppi.SetAckA(true);
        (ppi.In(2) & 0x80).Should().Be(0x80); // ACK zwalnia OBF#
        (ppi.In(2) & 0x08).Should().Be(0x08); // INTR po ACK↑

        ppi.Out(0, 0x3C);
        (ppi.In(2) & 0x08).Should().Be(0); // zapis kasuje INTR
    }

    [Fact]
    public void Mode1OutputA_ShouldNotSetIntrWithoutInte()
    {
        var ppi = new Ppi8255();
        ppi.Out(3, 0xA0);
        ppi.Out(0, 0xA5);
        ppi.SetAckA(false);
        ppi.SetAckA(true);

        (ppi.In(2) & 0x08).Should().Be(0);
    }

    [Fact]
    public void Mode1InputB_ShouldUseStrobeOnPc0AndIbfOnPc1()
    {
        var ppi = new Ppi8255 { PortBInput = 0x3C };
        ppi.Out(3, 0x86); // grupa B: tryb 1, port B wejście
        ppi.Out(3, 0x05); // BSR PC2 = 1: INTE_B

        ppi.SetStrobeB(false);
        (ppi.In(2) & 0x02).Should().Be(0x02);
        ppi.SetStrobeB(true);
        (ppi.In(2) & 0x04).Should().Be(0x04);

        ppi.In(1).Should().Be(0x3C);
        (ppi.In(2) & 0x06).Should().Be(0);
    }

    [Fact]
    public void Mode2PortA_ShouldCombineObfAckAndIbfStb()
    {
        var ppi = new Ppi8255 { PortAInput = 0x5A };
        ppi.Out(3, 0xC0); // grupa A: tryb 2

        ppi.Out(0, 0xA5);
        (ppi.In(2) & 0x80).Should().Be(0);
        ppi.SetAckA(false);
        ppi.SetAckA(true);
        (ppi.In(2) & 0x80).Should().Be(0x80);

        ppi.SetStrobeA(false);
        (ppi.In(2) & 0x20).Should().Be(0x20);
        ppi.In(0).Should().Be(0x5A);
        (ppi.In(2) & 0x20).Should().Be(0);
    }

    [Fact]
    public void Mode0_ShouldIgnoreStrobeLines()
    {
        var ppi = new Ppi8255 { PortAInput = 0x12 };
        ppi.Out(3, 0x90); // port A wejście, PC4-7 wyjście (IBF/INTR nie są wtedy pinami)
        ppi.Out(3, 0x09); // BSR PC4 = 1

        ppi.SetStrobeA(false);
        ppi.SetStrobeA(true);

        ppi.In(0).Should().Be(0x12);
        (ppi.In(2) & 0x28).Should().Be(0);
    }
}
