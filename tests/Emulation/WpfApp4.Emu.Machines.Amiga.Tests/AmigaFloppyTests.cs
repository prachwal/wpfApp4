using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.Amiga;

namespace WpfApp4.Emu.Machines.Amiga.Tests;

// Amiga Hardware Reference Manual, chapter 5 (Floppy), and the trackdisk MFM layout. Register offsets are relative to
// $DFF000. Expected values are worked out by hand in each comment; none are copied from the code's output.
public sealed class AmigaFloppyTests
{
    private const uint CiaBPrb = 0xBFD100, CiaBDdrb = 0xBFD300, CiaAPra = 0xBFE001;
    private const int LinesPerRevolution = AmigaMfm.TrackWords / 2; // 6334 words, two per scanline: 3167
    // PRB bits: 7 /MTR, 6-3 /SEL3-/SEL0, 2 /SIDE, 1 DIR, 0 /STEP. 1 is high (inactive).
    private const byte Deselected = 0xFF, Df0MotorOff = 0xF7, Df0MotorOn = 0x77, Df1MotorOff = 0xEF;

    [Fact]
    public void SectorZeroOfTrackZeroEncodesToTheHandWorkedBits()
    {
        // Sector 0 starts after the 700 byte gap, at byte 700: preamble $AAAAAAAA (700), sync $44894489 (704).
        // Info long $FF00000B (track 0, sector 0, 11 sectors to the gap): odd = $55000005, even = $55000001.
        // Clock bits sit where both data neighbours are 0: $002AAAA0 for the odd long and $002AAAA8 for the even one.
        byte[] track = new byte[AmigaMfm.TrackBytes];
        AmigaMfm.EncodeTrack(new byte[AmigaFloppy.ImageBytes], 0, 0, track);
        Assert.Equal(new byte[] { 0xAA, 0xAA, 0xAA, 0xAA, 0x44, 0x89, 0x44, 0x89 }, track[700..708]);
        Assert.Equal(new byte[] { 0x55, 0x2A, 0xAA, 0xA5 }, track[708..712]); // $55000005 | $002AAAA0
        Assert.Equal(new byte[] { 0x55, 0x2A, 0xAA, 0xA9 }, track[712..716]); // $55000001 | $002AAAA8
    }

    [Fact]
    public void EveryTrackDecodesBackToItsSectors()
    {
        byte[] image = Pattern();
        byte[] back = new byte[AmigaFloppy.ImageBytes];
        foreach (int trackIndex in new[] { 0, 1, 158, 159 })
        {
            byte[] track = new byte[AmigaMfm.TrackBytes];
            AmigaMfm.EncodeTrack(image, trackIndex / 2, trackIndex % 2, track);
            Assert.Equal(11, AmigaMfm.DecodeTrack(track, back, trackIndex));
            int start = trackIndex * 11 * 512;
            Assert.Equal(image[start..(start + 11 * 512)], back[start..(start + 11 * 512)]);
        }
    }

    [Fact]
    public void ADamagedDataLongFailsItsSectorChecksumAndNothingElse()
    {
        byte[] image = Pattern();
        byte[] track = new byte[AmigaMfm.TrackBytes];
        AmigaMfm.EncodeTrack(image, 0, 0, track);
        // Sector 4 starts at byte 700 + 4 * 1088 = 5052. Its data odd longs start 64 bytes in; flip bit 0 of the first one.
        track[5052 + 64 + 3] ^= 0x01;
        byte[] back = new byte[AmigaFloppy.ImageBytes];
        Assert.Equal(10, AmigaMfm.DecodeTrack(track, back, 0));
        Assert.Equal(new byte[512], back[(4 * 512)..(5 * 512)]); // the bad sector is not written back
        Assert.Equal(image[..(4 * 512)], back[..(4 * 512)]);
    }

    [Fact]
    public void TrackdiskReadsOneSectorThroughTheRegistersAndDsklenStops()
    {
        AmigaMachine machine = Create();
        byte[] image = Pattern();
        machine.Bus.Floppy.Insert(0, image, writeProtected: false);
        SelectDf0Motor(machine);
        WriteWord(machine, 0x09E, 0x8400); // ADKCON: WORDSYNC
        WriteWord(machine, 0x07E, 0x4489); // DSKSYNC
        WriteWord(machine, 0x020, 0x0000); WriteWord(machine, 0x022, 0x4000); // DSKPT
        WriteWord(machine, 0x096, 0x8210); // DMACON: DSKEN and DMAEN
        WriteWord(machine, 0x024, 0x821D); WriteWord(machine, 0x024, 0x821D); // DSKLEN 541 words, written twice

        // The sync is the first $4489 pair at word 352; the transfer starts with the word after the first sync (the second
        // $4489), so 1 + 4 (info) + 16 (label) + 4 (header sum) + 4 (data sum) + 512 (data) = 541 words.
        RunUntil(machine, () => (Word(machine, 0x01E) & 0x0002) != 0, 4 * LinesPerRevolution);
        Assert.NotEqual(0, Word(machine, 0x01E) & 0x1000); // DSKSYN raised on the match
        Assert.Equal(0, Word(machine, 0x01A) & 0x4000); // DMA stopped (DMAON clear)

        byte[] track = new byte[AmigaMfm.TrackBytes];
        track[0] = 0x44; track[1] = 0x89; // the sync that was matched
        for (int word = 0; word < 541; word++)
        {
            track[2 + word * 2] = machine.Bus.ChipRam[0x4000 + word * 2];
            track[3 + word * 2] = machine.Bus.ChipRam[0x4000 + word * 2 + 1];
        }
        byte[] back = new byte[AmigaFloppy.ImageBytes];
        Assert.Equal(1, AmigaMfm.DecodeTrack(track, back, 0));
        Assert.Equal(image[..512], back[..512]);
    }

    [Fact]
    public void DmaWriteBackChangesTheImageOnlyWhenItIsNotProtected()
    {
        byte[] changed = Pattern();
        Array.Fill(changed, (byte)0x5A, 2 * 512, 512); // sector 2 of track 0
        byte[] newTrack = new byte[AmigaMfm.TrackBytes];
        AmigaMfm.EncodeTrack(changed, 0, 0, newTrack);

        foreach (bool protectedDisk in new[] { false, true })
        {
            AmigaMachine machine = Create();
            byte[] image = Pattern();
            machine.Bus.Floppy.Insert(0, image, writeProtected: protectedDisk);
            SelectDf0Motor(machine);
            newTrack.CopyTo(machine.Bus.ChipRam, 0x5000);
            WriteWord(machine, 0x020, 0x0000); WriteWord(machine, 0x022, 0x5000);
            WriteWord(machine, 0x096, 0x8210);
            WriteWord(machine, 0x024, 0xD8BE); WriteWord(machine, 0x024, 0xD8BE); // write, 6334 words

            RunUntil(machine, () => (Word(machine, 0x01E) & 0x0002) != 0, 4 * LinesPerRevolution);
            if (protectedDisk)
            {
                Assert.Equal(Pattern(), machine.Bus.Floppy.Image(0)); // the image stays as it was
                Assert.False(machine.Bus.Floppy.IsDirty(0));
            }
            else
            {
                Assert.Equal(changed, machine.Bus.Floppy.Image(0));
                Assert.True(machine.Bus.Floppy.IsDirty(0));
            }
        }
    }

    [Fact]
    public void StepTk0ChngAndWriteProtectFollowTheSelectedDriveAndItsDisk()
    {
        AmigaMachine machine = Create();
        Drive(machine, Deselected);
        Drive(machine, Df0MotorOff);
        // No disk: RDY high (motor off, DF0 does not pull it), TK0 low on cylinder 0, WPRO high, CHNG low.
        Assert.Equal(0x28, Pins(machine) & 0x3C);

        machine.Bus.Floppy.Insert(0, Pattern(), writeProtected: true);
        // The insert leaves /CHNG low; the protected disk pulls /WPRO low. 0x20 = RDY only.
        Assert.Equal(0x20, Pins(machine) & 0x3C);

        Step(machine, Df0MotorOff & ~0x02); // DIR low: towards higher cylinders
        // One pulse: cylinder 1, TK0 released, /CHNG cleared by the step with a disk present. 0x20 | 0x10 | 0x04.
        Assert.Equal(0x34, Pins(machine) & 0x3C);

        Step(machine, Df0MotorOff | 0x02); // DIR high: back to cylinder 0
        Assert.Equal(0x24, Pins(machine) & 0x3C);
        Step(machine, Df0MotorOff | 0x02); // at cylinder 0 the head stops
        Assert.Equal(0x24, Pins(machine) & 0x3C);

        machine.Bus.Floppy.Eject(0);
        Assert.Equal(0x28, Pins(machine) & 0x3C); // no disk again: /CHNG low, /WPRO high
    }

    [Fact]
    public void MotorStateIsLatchedWhenTheDriveIsSelectedAndRdyFollowsIt()
    {
        AmigaMachine machine = Create();
        Drive(machine, Deselected);
        Drive(machine, Df0MotorOn); // /SEL0 falls with /MTR low: the motor starts
        Assert.Equal(0, Pins(machine) & 0x20); // RDY low, the drive is ready

        Drive(machine, Deselected);
        Drive(machine, Df1MotorOff); // external DF1 with its motor off pulls RDY low (drive ID all ones)
        Assert.Equal(0, Pins(machine) & 0x20);
        Assert.Equal(0x08, Pins(machine) & 0x3C); // DF1 has no disk: TK0 low, WPRO high, CHNG low (bits 4, 3, 2)
    }

    [Fact]
    public void IndexPulsesCiaBFlagOncePerRevolutionWhileTheMotorRuns()
    {
        AmigaMachine machine = Create();
        machine.Bus.Floppy.Insert(0, Pattern(), writeProtected: false);
        Drive(machine, Deselected);
        Drive(machine, Df0MotorOn);
        // A revolution is 6334 words, two per scanline: the wrap comes on the 3167th line.
        RunLines(machine, LinesPerRevolution - 1);
        Assert.Equal(0, machine.Bus.CiaB.ReadRegister(13) & 0x10);
        RunLines(machine, 1);
        Assert.Equal(0x10, machine.Bus.CiaB.ReadRegister(13) & 0x10);
    }

    [Fact]
    public void DsklenNeedsTwoWritesBeforeTheDmaArms()
    {
        AmigaMachine machine = Create();
        machine.Bus.Floppy.Insert(0, new byte[AmigaFloppy.ImageBytes], writeProtected: false);
        SelectDf0Motor(machine);
        WriteWord(machine, 0x020, 0x0000); WriteWord(machine, 0x022, 0x4000);
        WriteWord(machine, 0x096, 0x8210);

        WriteWord(machine, 0x024, 0x800A); // ten words, but one write does not arm the DMA
        RunLines(machine, 5);
        Assert.Equal(0, Word(machine, 0x01E) & 0x0002);
        Assert.Equal(0, Word(machine, 0x01A) & 0x4000);

        WriteWord(machine, 0x024, 0x800A);
        Assert.NotEqual(0, Word(machine, 0x01A) & 0x4000); // DMAON
        RunLines(machine, 4); // eight words: not finished yet
        Assert.Equal(0, Word(machine, 0x01E) & 0x0002);
        RunLines(machine, 1); // the tenth word
        Assert.NotEqual(0, Word(machine, 0x01E) & 0x0002); // DSKBLK
        // The gap is $AA bytes, so the ten words at the head (still in the gap after 5 lines) are $AAAA.
        for (int i = 0; i < 20; i++) Assert.Equal(0xAA, machine.Bus.ChipRam[0x4000 + i]);
    }

    [Fact]
    public void MouseButtonOnPa6KeepsTheDriveStatusPins()
    {
        AmigaMachine machine = Create();
        machine.Bus.Floppy.Insert(0, Pattern(), writeProtected: false);
        Drive(machine, Deselected);
        Drive(machine, Df0MotorOn); // motor on, cylinder 0: RDY low, TK0 low; the disk is unprotected and changed
        // PA6 high, RDY low, TK0 low, WPRO high, CHNG low: bits 6..2 are 1 0 0 1 0 -> 0x48 with the button up.
        Assert.Equal(0x48, Pins(machine) & 0x7C);
        machine.Bus.SetMouseButtons(left: true, right: false);
        Assert.Equal(0x08, Pins(machine) & 0x7C); // PA6 pulled low by the button; the drive bits are unchanged
    }

    [Fact]
    public void InsertRejectsAWrongSizeAndAMissingDrive()
    {
        AmigaFloppy floppy = Create().Bus.Floppy;
        Assert.Throws<ArgumentException>(() => floppy.Insert(0, new byte[901119], false));
        Assert.Throws<ArgumentOutOfRangeException>(() => floppy.Insert(2, new byte[AmigaFloppy.ImageBytes], false));
    }

    [Fact]
    public void FloppyStateSurvivesASnapshotAndAnOldSnapshotWithoutItLoads()
    {
        AmigaMachine machine = Create();
        machine.Bus.Floppy.Insert(0, Pattern(), writeProtected: false);
        SelectDf0Motor(machine);
        Step(machine, Df0MotorOn & ~0x02);
        Step(machine, Df0MotorOn & ~0x02);
        RunLines(machine, 10);

        AmigaMachineSnapshot snapshot = machine.Capture();
        AmigaMachine restored = Create();
        restored.Bus.Floppy.Insert(0, Pattern(), writeProtected: false);
        restored.Restore(snapshot);
        Assert.Equal(snapshot.Bus.Custom.Floppy, restored.Capture().Bus.Custom.Floppy);
        Assert.Equal(2, restored.Bus.Floppy.Capture().CylinderDf0);
        // Cylinder 2 with the motor on: RDY low, TK0 high, WPRO high (no protect), CHNG high (cleared by the steps). 0x10 | 0x08 | 0x04.
        Assert.Equal(0x1C, Pins(restored) & 0x3C);

        AmigaCustomSnapshot withoutFloppy = snapshot.Bus.Custom with { Floppy = null };
        AmigaMachine old = Create();
        old.Bus.Custom.Restore(withoutFloppy);
        Assert.Equal(0xFF, old.Bus.Floppy.Capture().Control);
    }

    [Fact]
    public void DsklenWithDmaenClearAbortsAWaitingReadAndNothingIsWritten()
    {
        AmigaMachine machine = Create();
        SelectDf0Motor(machine); // no disk yet: the track is empty, so the read waits for a sync
        WriteWord(machine, 0x09E, 0x8400); // WORDSYNC
        WriteWord(machine, 0x07E, 0x4489);
        WriteWord(machine, 0x020, 0x0000); WriteWord(machine, 0x022, 0x4000);
        WriteWord(machine, 0x096, 0x8210);
        WriteWord(machine, 0x024, 0x821D); WriteWord(machine, 0x024, 0x821D);
        RunLines(machine, 10);

        WriteWord(machine, 0x024, 0x4000); // DMAEN clear: the DMA stops
        Assert.Equal(0, Word(machine, 0x01A) & 0x4000); // DMAON clear
        machine.Bus.Floppy.Insert(0, Pattern(), writeProtected: false);
        RunLines(machine, 2 * LinesPerRevolution); // the sync is on the disk now, and still nothing happens
        Assert.Equal(0, Word(machine, 0x01E) & 0x0002); // no DSKBLK
        for (int i = 0; i < 64; i++) Assert.Equal(0, machine.Bus.ChipRam[0x4000 + i]);

        WriteWord(machine, 0x024, 0x821D); // one write after the abort does not arm: the count started again
        Assert.Equal(0, Word(machine, 0x01A) & 0x4000);
    }

    [Fact]
    public void AWriteOfIdenticalDataDoesNotSetDirty()
    {
        AmigaMachine machine = Create();
        machine.Bus.Floppy.Insert(0, Pattern(), writeProtected: false);
        SelectDf0Motor(machine);
        StartWrite(machine, EncodedTrack(Pattern(), 0), AmigaMfm.TrackWords);
        RunUntilBlock(machine);
        Assert.Equal(Pattern(), machine.Bus.Floppy.Image(0));
        Assert.False(machine.Bus.Floppy.IsDirty(0));
    }

    [Fact]
    public void APartlyWrittenSectorIsNotCommitted()
    {
        // Sector 3 starts at word 1982; its data begins at word 2014. Writing 2100 words covers only part of that data.
        byte[] image = Pattern();
        byte[] changed = Pattern();
        Array.Fill(changed, (byte)0x5A, 3 * 512, 512);
        AmigaMachine machine = Create();
        machine.Bus.Floppy.Insert(0, image, writeProtected: false);
        SelectDf0Motor(machine);
        StartWrite(machine, EncodedTrack(changed, 0), 2100);
        RunUntilBlock(machine);
        Assert.Equal(Pattern(), machine.Bus.Floppy.Image(0));
        Assert.False(machine.Bus.Floppy.IsDirty(0));
    }

    [Fact]
    public void TheFirstCopyOfASectorInTheDecodeWindowWins()
    {
        byte[] image = Pattern();
        byte[] track = EncodedTrack(image, 0);
        byte[] stale = Pattern();
        Array.Fill(stale, (byte)0x77, 0, 512);
        byte[] staleTrack = EncodedTrack(stale, 0);
        // A stale copy of sector 0 later in the buffer: bytes 700-1787 of the stale track land at byte 6000. That
        // overwrites the tails of sectors 4 and 5, so nine sectors stay valid.
        Array.Copy(staleTrack, 700, track, 6000, 1088);
        byte[] back = new byte[AmigaFloppy.ImageBytes];
        Assert.Equal(9, AmigaMfm.DecodeTrack(track, back, 0, 0, out bool changed));
        Assert.Equal(image[..512], back[..512]);
        Assert.True(changed);
    }

    [Fact]
    public void ASnapshotTakenMidWriteKeepsTheWrittenPartAndCommitsOnlyToAMatchingMedium()
    {
        byte[] changed = ChangedImage();
        AmigaMachine machine = Create();
        machine.Bus.Floppy.Insert(0, Pattern(), writeProtected: false);
        SelectDf0Motor(machine);
        StartWrite(machine, EncodedTrack(changed, 0), AmigaMfm.TrackWords);
        RunLines(machine, 1000); // 2000 words are written: sector 2 is among them
        AmigaMachineSnapshot snapshot = machine.Capture();
        Assert.NotNull(snapshot.Bus.Custom.Floppy!.Track);

        AmigaMachine noDisk = Create();
        noDisk.Restore(snapshot);
        RunUntilBlock(noDisk);
        Assert.False(noDisk.Bus.Floppy.HasDisk(0)); // nothing to commit to; the block still ends the DMA

        AmigaMachine withDisk = Create();
        withDisk.Bus.Floppy.Insert(0, Pattern(), writeProtected: false);
        withDisk.Restore(snapshot);
        RunUntilBlock(withDisk);
        Assert.Equal(changed, withDisk.Bus.Floppy.Image(0)); // the part written before the snapshot is there
        Assert.True(withDisk.Bus.Floppy.IsDirty(0));
    }

    [Fact]
    public void AMediumChangedDuringAWriteReceivesNothingAndDskblkStillFires()
    {
        foreach (bool eject in new[] { false, true })
        {
            AmigaMachine machine = Create();
            byte[] original = Pattern();
            machine.Bus.Floppy.Insert(0, original, writeProtected: false);
            SelectDf0Motor(machine);
            StartWrite(machine, EncodedTrack(ChangedImage(), 0), AmigaMfm.TrackWords);
            RunLines(machine, 1000);
            byte[] replacement = Pattern();
            if (eject) machine.Bus.Floppy.Eject(0);
            else machine.Bus.Floppy.Insert(0, replacement, writeProtected: false);
            RunUntilBlock(machine);
            Assert.Equal(Pattern(), original);
            if (!eject) Assert.Equal(Pattern(), replacement);
            Assert.False(machine.Bus.Floppy.IsDirty(0));
        }
    }

    [Fact]
    public void InsertingIntoTheOtherDriveDoesNotDisturbAWrite()
    {
        AmigaMachine machine = Create();
        machine.Bus.Floppy.Insert(0, Pattern(), writeProtected: false);
        SelectDf0Motor(machine);
        StartWrite(machine, EncodedTrack(ChangedImage(), 0), AmigaMfm.TrackWords);
        RunLines(machine, 1000);
        byte[] other = Pattern();
        machine.Bus.Floppy.Insert(1, other, writeProtected: false);
        RunUntilBlock(machine);
        Assert.Equal(ChangedImage(), machine.Bus.Floppy.Image(0));
        Assert.True(machine.Bus.Floppy.IsDirty(0));
        Assert.Equal(Pattern(), other);
        Assert.False(machine.Bus.Floppy.IsDirty(1));
    }

    [Fact]
    public void DsksynFollowsTheComparatorWithoutWordsyncAndTheMatchedWordIsTransferred()
    {
        AmigaMachine machine = Create();
        machine.Bus.Floppy.Insert(0, Pattern(), writeProtected: false);
        SelectDf0Motor(machine);
        WriteWord(machine, 0x07E, 0x4489); // DSKSYNC; WORDSYNC stays off
        WriteWord(machine, 0x020, 0x0000); WriteWord(machine, 0x022, 0x4000);
        WriteWord(machine, 0x096, 0x8210);
        WriteWord(machine, 0x024, 0x8190); WriteWord(machine, 0x024, 0x8190); // 400 words from the head
        RunUntil(machine, () => (Word(machine, 0x01E) & 0x1000) != 0, 4 * LinesPerRevolution);
        // The gap is words 0-351; the first $4489 is word 352 and it is transferred with the rest.
        Assert.Equal(0x44, machine.Bus.ChipRam[0x4000 + 704]);
        Assert.Equal(0x89, machine.Bus.ChipRam[0x4000 + 705]);
        RunUntilBlock(machine);
    }

    [Fact]
    public void ASideZeroSelectsHeadOneForTheDmaRead()
    {
        byte[] image = Pattern();
        AmigaMachine machine = Create();
        machine.Bus.Floppy.Insert(0, image, writeProtected: false);
        Drive(machine, Deselected);
        Drive(machine, 0x73); // motor on, DF0, /SIDE low (head 1), DIR and /STEP high
        WriteWord(machine, 0x09E, 0x8400); WriteWord(machine, 0x07E, 0x4489);
        WriteWord(machine, 0x020, 0x0000); WriteWord(machine, 0x022, 0x4000);
        WriteWord(machine, 0x096, 0x8210);
        WriteWord(machine, 0x024, 0x821D); WriteWord(machine, 0x024, 0x821D);
        RunUntilBlock(machine);
        byte[] back = new byte[AmigaFloppy.ImageBytes];
        Assert.Equal(1, AmigaMfm.DecodeTrack(FakeTrack(machine), back, 1)); // track 1 = cylinder 0, head 1
        Assert.Equal(image[(11 * 512)..(12 * 512)], back[(11 * 512)..(12 * 512)]);
    }

    [Fact]
    public void TheMotorLatchIgnoresMtrChangesWhileTheDriveStaysSelected()
    {
        AmigaMachine machine = Create();
        Drive(machine, Deselected);
        Drive(machine, Df0MotorOn);
        Assert.Equal(0, Pins(machine) & 0x20); // latched on: RDY low
        Drive(machine, Df0MotorOff); // still selected: /MTR going high does not stop the motor
        Assert.Equal(0, Pins(machine) & 0x20);
        Drive(machine, Deselected);
        Drive(machine, Df0MotorOff); // selected again with /MTR high: latched off
        Assert.NotEqual(0, Pins(machine) & 0x20);
        Drive(machine, Df0MotorOn); // /MTR going low while still selected: not latched
        Assert.NotEqual(0, Pins(machine) & 0x20);
        Drive(machine, Deselected);
        Drive(machine, Df0MotorOn); // selected with /MTR low: latched on
        Assert.Equal(0, Pins(machine) & 0x20);
    }

    [Fact]
    public void RestoreRejectsAHeadPositionOrCylinderOutOfRange()
    {
        AmigaFloppy floppy = Create().Bus.Floppy;
        AmigaFloppySnapshot good = floppy.Capture();
        Assert.Throws<ArgumentException>(() => floppy.Restore(good with { Position = AmigaMfm.TrackWords }));
        Assert.Throws<ArgumentException>(() => floppy.Restore(good with { Position = -1 }));
        Assert.Throws<ArgumentException>(() => floppy.Restore(good with { CylinderDf0 = 80 }));
        Assert.Throws<ArgumentException>(() => floppy.Restore(good with { CylinderDf1 = -1 }));
        floppy.Restore(good); // in range: accepted
    }

    [Fact]
    public void ResetLeavesTheHeadWhereItWas()
    {
        AmigaMachine machine = Create();
        machine.Bus.Floppy.Insert(0, Pattern(), writeProtected: false);
        SelectDf0Motor(machine);
        Step(machine, Df0MotorOn & ~0x02);
        Step(machine, Df0MotorOn & ~0x02);
        machine.Reset();
        Assert.Equal(2, machine.Bus.Floppy.Capture().CylinderDf0);
    }

    [Fact]
    public void AnOldStateWithoutFloppyPartTakesTheDriveLinesFromPortB()
    {
        AmigaMachine machine = Create();
        machine.Bus.Floppy.Insert(0, Pattern(), writeProtected: false);
        SelectDf0Motor(machine);
        AmigaMachineSnapshot current = machine.Capture();
        AmigaMachineSnapshot old = current with { Bus = current.Bus with { Custom = current.Bus.Custom with { Floppy = null } } };
        AmigaMachine restored = Create();
        restored.Bus.Floppy.Insert(0, Pattern(), writeProtected: false);
        restored.Restore(old);
        Assert.Equal(0x77, restored.Bus.Floppy.Capture().Control);
        Assert.Equal(0, Pins(restored) & 0x20); // motor on, RDY low
    }

    [Fact]
    public void ARotatingDriveWithNoDiskPulsesNoIndex()
    {
        AmigaMachine machine = Create();
        Drive(machine, Deselected);
        Drive(machine, Df0MotorOn);
        RunLines(machine, LinesPerRevolution + 10);
        Assert.Equal(0, machine.Bus.CiaB.ReadRegister(13) & 0x10);
    }

    [Fact]
    public void ASnapshotMidWriteOntoAGenuinelyDifferentDiskCommitsNothing()
    {
        AmigaMachine machine = Create();
        machine.Bus.Floppy.Insert(0, Pattern(), writeProtected: false);
        SelectDf0Motor(machine);
        StartWrite(machine, EncodedTrack(ChangedImage(), 0), AmigaMfm.TrackWords);
        RunLines(machine, 1000);
        AmigaMachineSnapshot snapshot = machine.Capture();
        Assert.NotNull(snapshot.Bus.Custom.Floppy!.Track);

        AmigaMachine restored = Create();
        restored.Bus.Floppy.Insert(0, OtherPattern(), writeProtected: false);
        restored.Restore(snapshot);
        RunUntilBlock(restored);
        Assert.Equal(OtherPattern(), restored.Bus.Floppy.Image(0));
        Assert.False(restored.Bus.Floppy.IsDirty(0));
    }

    [Fact]
    public void ASwappedDiskDuringAWriteIsNotBoundBySnapshotAndLeaksNothingIntoTheOriginal()
    {
        AmigaMachine machine = Create();
        byte[] diskA = Pattern();
        machine.Bus.Floppy.Insert(0, diskA, writeProtected: false);
        SelectDf0Motor(machine);
        StartWrite(machine, EncodedTrack(ChangedImage(), 0), AmigaMfm.TrackWords);
        RunLines(machine, 1000);
        machine.Bus.Floppy.Insert(0, OtherPattern(), writeProtected: false); // disk B: the buffer now holds B's track
        AmigaMachineSnapshot snapshot = machine.Capture();
        Assert.Null(snapshot.Bus.Custom.Floppy!.Track); // the buffer is not A's write any more: not saved as bound

        AmigaMachine restored = Create();
        restored.Bus.Floppy.Insert(0, Pattern(), writeProtected: false); // disk A again
        restored.Restore(snapshot);
        RunUntilBlock(restored);
        Assert.Equal(Pattern(), restored.Bus.Floppy.Image(0));
        Assert.False(restored.Bus.Floppy.IsDirty(0));
    }

    [Fact]
    public void AWriteArmedButNotStartedTakesNoTrackFromTheSnapshotAndWritesOnlyToTheDiskThere()
    {
        AmigaMachine machine = Create();
        machine.Bus.Floppy.Insert(0, Pattern(), writeProtected: false);
        SelectDf0Motor(machine);
        StartWrite(machine, EncodedTrack(ChangedImage(), 0), 2100); // armed; no word has passed the head yet
        AmigaFloppySnapshot state = machine.Bus.Floppy.Capture();
        Assert.False(state.WriteStarted);
        Assert.Null(state.Track);

        AmigaMachine restored = Create();
        restored.Bus.Floppy.Insert(0, OtherPattern(), writeProtected: false);
        restored.Restore(machine.Capture());
        RunUntilBlock(restored);
        // The partial write starts on the disk that is there now. Sectors 4-10 were not written, so they must stay that disk's own.
        byte[] image = restored.Bus.Floppy.Image(0)!;
        Assert.Equal(OtherPattern()[(4 * 512)..(11 * 512)], image[(4 * 512)..(11 * 512)]);
    }

    [Fact]
    public void ReArmingDsklenDropsTheStateOfTheWriteBeforeIt()
    {
        AmigaMachine machine = Create();
        machine.Bus.Floppy.Insert(0, Pattern(), writeProtected: false);
        SelectDf0Motor(machine);
        StartWrite(machine, EncodedTrack(ChangedImage(), 0), AmigaMfm.TrackWords);
        RunLines(machine, 1000);
        Assert.True(machine.Bus.Floppy.Capture().WriteStarted);

        WriteWord(machine, 0x020, 0x0000); WriteWord(machine, 0x022, 0x5000); // the same chip data again
        WriteWord(machine, 0x024, 0xD8BE); WriteWord(machine, 0x024, 0xD8BE); // re-armed without a bit-15-clear write
        AmigaFloppySnapshot state = machine.Bus.Floppy.Capture();
        Assert.False(state.WriteStarted);
        Assert.Null(state.Track);
        RunUntilBlock(machine);
        Assert.Equal(ChangedImage(), machine.Bus.Floppy.Image(0));
        Assert.True(machine.Bus.Floppy.IsDirty(0));
    }

    [Fact]
    public void ASnapshotAfterDeselectingMidWriteKeepsItsDriveAndItsWords()
    {
        AmigaMachine machine = Create();
        machine.Bus.Floppy.Insert(0, Pattern(), writeProtected: false);
        SelectDf0Motor(machine);
        StartWrite(machine, EncodedTrack(ChangedImage(), 0), AmigaMfm.TrackWords);
        RunLines(machine, 1000);
        Drive(machine, Deselected); // the write stops: no drive spins
        AmigaMachineSnapshot snapshot = machine.Capture();
        Assert.Equal(0, snapshot.Bus.Custom.Floppy!.WriteDrive);

        AmigaMachine restored = Create();
        restored.Bus.Floppy.Insert(0, Pattern(), writeProtected: false);
        restored.Bus.Floppy.Insert(1, OtherPattern(), writeProtected: false);
        restored.Restore(snapshot);
        Drive(restored, Df0MotorOn); // DF0 again, the same track
        RunUntilBlock(restored);
        Assert.Equal(ChangedImage(), restored.Bus.Floppy.Image(0));
        Assert.True(restored.Bus.Floppy.IsDirty(0));
        Assert.Equal(OtherPattern(), restored.Bus.Floppy.Image(1));
        Assert.False(restored.Bus.Floppy.IsDirty(1));
    }

    [Theory]
    [InlineData(true, (ushort)0)]
    [InlineData(true, (ushort)0x4000)]
    [InlineData(false, (ushort)0x4000)]
    public void RestoreRejectsAnArmedLengthOutOfRange(bool armed, ushort length)
    {
        AmigaFloppy floppy = Create().Bus.Floppy;
        AmigaFloppySnapshot good = floppy.Capture();
        if (armed)
        {
            Assert.Throws<ArgumentException>(() => floppy.Restore(good with { Armed = true, Length = length }));
            floppy.Restore(good with { Armed = true, Length = 0x3FFF }); // the largest word count is accepted
        }
        else floppy.Restore(good with { Armed = false, Length = length }); // not armed: the length is not checked
    }

    private static byte[] OtherPattern()
    {
        byte[] image = new byte[AmigaFloppy.ImageBytes];
        for (int i = 0; i < image.Length; i++) image[i] = (byte)(i * 17 + 3);
        return image;
    }

    // Sector 2 of track 0 holds $5A.
    private static byte[] ChangedImage()
    {
        byte[] changed = Pattern();
        Array.Fill(changed, (byte)0x5A, 2 * 512, 512);
        return changed;
    }

    private static byte[] EncodedTrack(byte[] image, int trackIndex)
    {
        byte[] track = new byte[AmigaMfm.TrackBytes];
        AmigaMfm.EncodeTrack(image, trackIndex / 2, trackIndex % 2, track);
        return track;
    }

    // Starts a write DMA from chip RAM $5000 with the given word count, written twice (DSKLEN).
    private static void StartWrite(AmigaMachine machine, byte[] track, int words)
    {
        track.CopyTo(machine.Bus.ChipRam, 0x5000);
        WriteWord(machine, 0x020, 0x0000); WriteWord(machine, 0x022, 0x5000);
        WriteWord(machine, 0x096, 0x8210);
        WriteWord(machine, 0x024, (ushort)(0xC000 | words)); WriteWord(machine, 0x024, (ushort)(0xC000 | words));
    }

    private static void RunUntilBlock(AmigaMachine machine) =>
        RunUntil(machine, () => (Word(machine, 0x01E) & 0x0002) != 0, 4 * LinesPerRevolution);

    // The 541 words the read DMA put at $4000, behind the sync word that was matched.
    private static byte[] FakeTrack(AmigaMachine machine)
    {
        byte[] track = new byte[AmigaMfm.TrackBytes];
        track[0] = 0x44; track[1] = 0x89;
        for (int word = 0; word < 541; word++)
        {
            track[2 + word * 2] = machine.Bus.ChipRam[0x4000 + word * 2];
            track[3 + word * 2] = machine.Bus.ChipRam[0x4000 + word * 2 + 1];
        }
        return track;
    }

    // CIA-B port B as Kickstart leaves it: data deselected first, then the lines made outputs.
    private static AmigaMachine Create()
    {
        AmigaMachine machine = AmigaMachine.Create(AmigaProfile.All[0], new byte[256 * 1024]);
        Drive(machine, Deselected);
        machine.Bus.WriteByte(CiaBDdrb, 0xFF, M68kFunctionCode.SupervisorData);
        return machine;
    }

    private static byte[] Pattern()
    {
        byte[] image = new byte[AmigaFloppy.ImageBytes];
        for (int i = 0; i < image.Length; i++) image[i] = (byte)(i * 31 + (i >> 9));
        return image;
    }

    // Writes the drive select lines the way Kickstart does: data first, then the outputs (DDRB), so no false step.
    private static void SelectDf0Motor(AmigaMachine machine)
    {
        Drive(machine, Df0MotorOn);
        machine.Bus.WriteByte(CiaBDdrb, 0xFF, M68kFunctionCode.SupervisorData);
    }

    private static void Drive(AmigaMachine machine, byte control) =>
        machine.Bus.WriteByte(CiaBPrb, control, M68kFunctionCode.SupervisorData);

    // One step pulse: /STEP low, then high (the low-to-high edge moves the head).
    private static void Step(AmigaMachine machine, byte control)
    {
        Drive(machine, (byte)(control & ~0x01));
        Drive(machine, (byte)(control | 0x01));
    }

    private static byte Pins(AmigaMachine machine) => machine.Bus.ReadByte(CiaAPra, M68kFunctionCode.SupervisorData);

    private static int Word(AmigaMachine machine, uint register) =>
        machine.Bus.ReadWordBigEndian(AmigaBus.CustomStart + register, M68kFunctionCode.SupervisorData);

    private static void WriteWord(AmigaMachine machine, uint register, ushort value) =>
        machine.Bus.WriteWordBigEndian(AmigaBus.CustomStart + register, value, M68kFunctionCode.SupervisorData);

    private static void RunLines(AmigaMachine machine, int lines)
    {
        for (int line = 0; line < lines; line++) machine.Clock.Advance(AmigaProfile.CpuCyclesPerLine);
    }

    // Bounded: the test fails instead of looping if the hardware condition never comes.
    private static void RunUntil(AmigaMachine machine, Func<bool> done, int maxLines)
    {
        for (int line = 0; line < maxLines && !done(); line++) machine.Clock.Advance(AmigaProfile.CpuCyclesPerLine);
        Assert.True(done(), "The condition did not occur within the line limit.");
    }
}
