using Xunit;

namespace WpfApp4.Emu.Machines.Amiga.Tests;

public sealed class AmigaFloppyExternalDrivesTests
{
    [Theory]
    [InlineData(2, 0x20)] // /SEL2 = bit 5
    [InlineData(3, 0x40)] // /SEL3 = bit 6
    public void ExternalDrivesDf2AndDf3InsertSelectStepAndSnapshot(int drive, byte selectMask)
    {
        AmigaFloppy floppy = new();
        byte[] adf = new byte[AmigaFloppy.ImageBytes];
        adf[0] = (byte)(0xD0 + drive);

        floppy.Insert(drive, adf, writeProtected: true);
        Assert.True(floppy.HasDisk(drive));
        Assert.True(floppy.IsWriteProtected(drive));

        // Select drive with motor on (/MTR = bit 7 low, /SELn low).
        byte sel = (byte)(0xFF & ~selectMask & ~0x80);
        floppy.SetDriveControl(sel);
        Assert.True(floppy.IsMotorOn(drive));

        // External drives pull /RDY low even when motor is off, and /CHNG clears after a step pulse.
        floppy.SetDriveControl((byte)(0xFF & ~selectMask)); // deselect/reselect motor off
        floppy.SetDriveControl(0xFF);
        floppy.SetDriveControl((byte)(0xFF & ~selectMask));
        Assert.False(floppy.IsMotorOn(drive));
        Assert.Equal(0, floppy.CiaAPins & 0x20); // /RDY low

        // Step inward (DIR=0, /STEP pulse 0 -> 1).
        floppy.SetDriveControl((byte)(0xFF & ~selectMask & ~0x03));
        floppy.SetDriveControl((byte)(0xFF & ~selectMask & ~0x02));
        Assert.Equal(0x04, floppy.CiaAPins & 0x04); // /CHNG cleared (high)

        // Snapshot round-trip preserves DF2/DF3 cylinder & changed state.
        AmigaFloppySnapshot snap = floppy.Capture();
        floppy.SetDriveControl(0xFF);
        floppy.Eject(drive);
        Assert.False(floppy.HasDisk(drive));

        floppy.Insert(drive, adf, writeProtected: true);
        floppy.Restore(snap);
        Assert.Equal(drive == 2 ? 1 : 0, floppy.Capture().CylinderDf2);
        Assert.Equal(drive == 3 ? 1 : 0, floppy.Capture().CylinderDf3);
    }

    [Fact]
    public void DriveIndexOutOfRangeThrows()
    {
        AmigaFloppy floppy = new();
        Assert.Throws<ArgumentOutOfRangeException>(() => floppy.HasDisk(4));
        Assert.Throws<ArgumentOutOfRangeException>(() => floppy.HasDisk(-1));
    }

    [Fact]
    public void ConnectedDrivesOneKeepsDf0WorkingAndTreatsDf1ToDf3AsDisconnected()
    {
        AmigaFloppy floppy = new() { ConnectedDrives = 1 };
        byte[] adf = new byte[AmigaFloppy.ImageBytes];

        for (int drive = 0; drive < AmigaFloppy.DriveCount; drive++)
            floppy.Insert(drive, adf, writeProtected: true);

        Assert.True(floppy.HasDisk(0));
        Assert.False(floppy.HasDisk(1));
        Assert.False(floppy.HasDisk(2));
        Assert.False(floppy.HasDisk(3));

        // DF0 selects normally with motor on.
        floppy.SetDriveControl(unchecked((byte)(0xFF & ~0x08 & ~0x80)));
        Assert.True(floppy.IsMotorOn(0));
        Assert.Equal(0, floppy.CiaAPins & 0x20); // /RDY low while motor on

        // Deselect all, then attempt to select DF1, DF2, DF3 with motor on.
        floppy.SetDriveControl(0xFF);
        foreach ((int drive, byte selectMask) in new[] { (1, (byte)0x10), (2, (byte)0x20), (3, (byte)0x40) })
        {
            floppy.SetDriveControl(unchecked((byte)(0xFF & ~selectMask & ~0x80)));
            Assert.False(floppy.IsMotorOn(drive));
            Assert.Equal(0xFF, floppy.CiaAPins);
            floppy.SetDriveControl(0xFF);
        }
    }

    [Fact]
    public void HotUnpluggingSelectedExternalDriveStopsMotorAndResetsPins()
    {
        AmigaFloppy floppy = new();
        byte[] adf = new byte[AmigaFloppy.ImageBytes];
        floppy.Insert(1, adf, writeProtected: true);

        // Select DF1 with motor on (/SEL1 = bit 4 low, /MTR = bit 7 low).
        floppy.SetDriveControl(unchecked((byte)(0xFF & ~0x10 & ~0x80)));
        Assert.True(floppy.IsMotorOn(1));
        Assert.Equal(0, floppy.CiaAPins & 0x20); // /RDY low

        // Hot-unplug DF1-DF3 while DF1 is selected and spinning.
        floppy.ConnectedDrives = 1;
        Assert.False(floppy.IsMotorOn(1));
        Assert.False(floppy.HasDisk(1));
        Assert.Equal(0xFF, floppy.CiaAPins);
    }
}
