using WpfApp4.Emu.Machines.Apple2;

namespace WpfApp4.Emu.Machines.Apple2.Tests;

public sealed class Apple2Disk2CardTests
{
    [Fact]
    public void SlotSixMapsP5AndControllerSoftSwitches()
    {
        byte[] p5 = new byte[Apple2Disk2Card.PromSize];
        p5[0] = 0xA9;
        p5[0xFF] = 0x60;
        Apple2Disk2Card card = new(p5, new byte[Apple2Disk2Card.PromSize]);
        Apple2ExpansionBus slots = new();
        slots.Insert(6, card);
        Apple2Bus bus = new(new byte[Apple2Machine.RomLength], slots);

        Assert.Equal(0xA9, bus.Read(0xC600));
        Assert.Equal(0x60, bus.Read(0xC6FF));
        bus.Read(0xC0E9);
        Assert.True(card.MotorOn);
        bus.Read(0xC0EB);
        Assert.Equal(1, card.ActiveDrive);
        bus.Read(0xC0ED);
        Assert.True(card.Q6);
        bus.Read(0xC0EF);
        Assert.True(card.Q7);
    }

    [Fact]
    public void SequencerUsesP6AndAdvancesTrackBitsAtDiskRate()
    {
        byte[] p6 = new byte[Apple2Disk2Card.PromSize];
        p6[0] = 0x09; // Shift on a flux pulse.
        p6[0x10] = 0x0B; // Load the data bus when no pulse is present.
        Apple2Disk2Card card = new(new byte[Apple2Disk2Card.PromSize], p6);
        byte[] track = [0x80, 0x00];
        card.SetTrack(0, 0, track);
        card.WriteIo(0x0E, 0x5A);
        card.ReadIo(9); // Motor on.
        card.Advance(4); // Eight sequencer clocks advance one bit cell.
        card.Advance(4);
        Assert.Equal(0x5A, card.DataLatch);
    }

    [Fact]
    public void ReadSoftSwitchesExposeDataAndWriteProtectSenseOnly()
    {
        Apple2Disk2Card card = new(new byte[Apple2Disk2Card.PromSize], new byte[Apple2Disk2Card.PromSize]);

        Assert.Equal(0x80, card.ReadIo(0x0D));
        card.SetWriteProtected(0, false);
        Assert.Equal(0x00, card.ReadIo(0x0D));
        Assert.Equal(0x00, card.ReadIo(0x0C));
        Assert.Equal(0xFF, card.ReadIo(0x09));
        Assert.Equal(0xFF, card.ReadIo(0x0F));
    }

    [Fact]
    public void Q7WriteModeRequiresQ6LowAndWritableMedia()
    {
        byte[] p6 = new byte[Apple2Disk2Card.PromSize];
        Apple2Disk2Card card = new(new byte[Apple2Disk2Card.PromSize], p6);
        card.SetTrack(0, 0, [0x00]);
        card.SetWriteProtected(0, false);
        card.ReadIo(0x09); // Motor on.
        card.ReadIo(0x0F); // Q7 high.
        card.ReadIo(0x0D); // Q6 high is sense mode, not write mode.
        card.Advance(4);
        Assert.False(card.HasUnsavedChanges(0));

        card.ReadIo(0x0C); // Q6 low enables write data.
        card.Advance(4);
        Assert.True(card.HasUnsavedChanges(0));
    }

    [Fact]
    public void ConsecutiveWritesStayOnByteBoundariesAcrossStateRestore()
    {
        Apple2Disk2Card card = new(new byte[Apple2Disk2Card.PromSize], new byte[Apple2Disk2Card.PromSize]);
        card.SetTrack(0, 0, [0, 0, 0, 0]);
        card.SetWriteProtected(0, false);
        card.ReadIo(9);
        card.ReadIo(15);
        card.WriteIo(13, 0xD5);
        card.ReadIo(12);
        card.Advance(28);
        Apple2Disk2CardState state = card.CaptureState();

        card.WriteIo(13, 0xAA);
        card.ReadIo(12);
        Assert.Equal(0xAA, card.CopyTrack(0, 0)![1]);
        card.RestoreState(state);
        card.WriteIo(13, 0xAA);
        card.ReadIo(12);
        Assert.Equal(0xAA, card.CopyTrack(0, 0)![1]);
    }

    [Fact]
    public void P6LowOpcodesClearTheShiftRegister()
    {
        byte[] p6 = new byte[Apple2Disk2Card.PromSize];
        p6[0x10] = 0x0B; // Load CPU data when the medium bit is clear.
        p6[0x12] = 0x00; // Clear shift register on next sequencer step.
        Apple2Disk2Card card = new(new byte[Apple2Disk2Card.PromSize], p6);
        card.SetTrack(0, 0, [0x00]);
        card.WriteIo(0x00, 0xA5);
        card.ReadIo(0x09);
        card.Advance(1);
        Assert.Equal(0x00, card.DataLatch);
    }

    [Fact]
    public void ThirteenSectorCardUsesItsProfileInNameAndSaveState()
    {
        Apple2Disk2Card card = new(new byte[Apple2Disk2Card.PromSize], new byte[Apple2Disk2Card.PromSize], 13);
        Apple2Disk2CardState state = card.CaptureState();

        Assert.Equal(13, card.SectorsPerTrack);
        Assert.Contains("13-sector", card.Name, StringComparison.Ordinal);
        Assert.Equal(13, state.SectorsPerTrack);
        Assert.Throws<ArgumentException>(() => new Apple2Disk2Card([], new byte[Apple2Disk2Card.PromSize], 13));
        Apple2Disk2Card anotherProfile = new(new byte[Apple2Disk2Card.PromSize], new byte[Apple2Disk2Card.PromSize]);
        Assert.Throws<ArgumentException>(() => anotherProfile.RestoreState(state));
    }

    [Fact]
    public void DrivesKeepIndependentHeadAndRotationAndStateRestorePreservesTracks()
    {
        Apple2Disk2Card card = new(new byte[Apple2Disk2Card.PromSize], new byte[Apple2Disk2Card.PromSize]);
        byte[] track = [0xD5, 0xAA, 0x96];
        card.SetTrack(0, 0, track);
        card.ReadIo(9);
        card.ReadIo(1);
        card.ReadIo(3);
        int drive0Track = card.HeadTrack;
        Apple2Disk2CardState phaseState = card.CaptureState();
        Assert.True(phaseState.HeadPhase0 > 0);
        card.ReadIo(11);
        Assert.Equal(1, card.ActiveDrive);
        Assert.Equal(0, card.HeadTrack);
        card.ReadIo(10);
        Assert.Equal(drive0Track, card.HeadTrack);
        Apple2Disk2CardState state = card.CaptureState();

        card.Reset();
        Assert.Equal(track, card.CopyTrack(0, 0));
        card.RestoreState(state);
        Assert.Equal(0, card.ActiveDrive);
        Assert.Equal(track, card.CopyTrack(0, 0));
        Assert.Null(card.CopyTrack(1, 0));
    }
}
