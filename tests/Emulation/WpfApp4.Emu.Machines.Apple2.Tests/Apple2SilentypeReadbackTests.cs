namespace WpfApp4.Emu.Machines.Apple2.Tests;

public sealed class Apple2SilentypeReadbackTests
{
    [Fact]
    public void FallingLatchedClockShiftsAndLowStoreClockClears()
    {
        Apple2SilentypeCard card = new(new byte[Apple2SilentypeCard.RomLength]);
        card.WriteIo(1, 0x1D);
        card.WriteIo(1, 0x0D);
        Assert.Equal(1, card.CaptureState().Shift);
        card.WriteIo(1, 0x0C);
        Assert.Equal(1, card.CaptureState().Shift);
        card.WriteIo(1, 0x00);
        Assert.Equal(0, card.CaptureState().Shift);
    }

    [Fact]
    public void SafetyTimerCoolsTheHeadAfterPrinting()
    {
        Apple2SilentypeCard card = new(new byte[Apple2SilentypeCard.RomLength]);
        for (int bit = 15; bit >= 0; bit--)
            card.WriteIo(1, (byte)(0x0E | ((0x0200 >> bit) & 1)));
        card.WriteIo(1, 0x1C); card.WriteIo(1, 0x18);
        card.Advance(40_000); // Longer than the 10 ms safety cutoff and cooling time.
        card.WriteIo(1, 0x1C); card.WriteIo(1, 0x18);
        Apple2SilentypeState state = card.CaptureState();
        Assert.All(state.Temperatures, temperature => Assert.Equal(0, temperature));
        Assert.Contains((byte)8, Assert.Single(state.Pages));
    }

    [Fact]
    public void RelatchingAnEnabledPinDoesNotRestartItsSafetyTimer()
    {
        static void Send(Apple2SilentypeCard target, ushort word)
        {
            target.WriteIo(1, 0);
            for (int bit = 15; bit >= 0; bit--) target.WriteIo(1, (byte)(2 | ((word >> bit) & 1)));
            target.WriteIo(1, 0x10);
        }

        var card = new Apple2SilentypeCard(new byte[Apple2SilentypeCard.RomLength]);
        Send(card, 0x0600);
        card.Advance(6000);
        Send(card, 0x0200); // Pin 0 remains on, pin 1 turns off.
        var restored = new Apple2SilentypeCard(new byte[Apple2SilentypeCard.RomLength]);
        restored.RestoreState(card.CaptureState());
        foreach (var device in new[] { card, restored })
        {
            device.Advance(6000);
            Send(device, 0x0200);
            var state = device.CaptureState();
            Assert.Equal(0, state.Temperatures[0]);
            Assert.Equal(0, state.HeadOnCycles![1]);
            Assert.True(state.HeadOnCycles[0] > 6000);
            Send(device, 0);
            Send(device, 0x0200);
            device.Advance(100);
            Send(device, 0);
            Assert.InRange(device.CaptureState().Temperatures[0], 0.27, 0.29);
        }
    }

    [Fact]
    public void SerialReadbackUsesLatchedEnableAndSurvivesRestore()
    {
        Apple2SilentypeCard card = new(new byte[Apple2SilentypeCard.RomLength]);
        void Shift(ushort value)
        {
            for (int bit = 15; bit >= 0; bit--)
                card.WriteIo(1, (byte)(0x0E | ((value >> bit) & 1)));
        }

        Shift(0x0100); // Enable serial readback in the parallel latch.
        card.WriteIo(1, 0x1C); card.WriteIo(1, 0x18);
        Shift(0x8000);
        Assert.Equal(0x80, card.ReadIo(2));
        card.WriteIo(1, 0x1C); // Latched shift clock high.
        Assert.Equal(0xC0, card.ReadIo(2));
        Apple2SilentypeState state = card.CaptureState();
        card.WriteIo(1, 0x18); // Disable readback in the parallel latch.
        Assert.Equal(0x40, card.ReadIo(2));
        card.RestoreState(state);
        Assert.Equal(0xC0, card.ReadIo(2));
    }
}
