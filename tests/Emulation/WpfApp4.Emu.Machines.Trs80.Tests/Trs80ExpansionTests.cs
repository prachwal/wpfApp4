namespace WpfApp4.Emu.Machines.Trs80.Tests;

/// <summary>The Expansion Interface as a unit that can be left out, with four drive positions.</summary>
public sealed class Trs80ExpansionTests
{
    [Fact]
    public void NewInterface_ShouldHaveOnlyDriveZeroConnected()
    {
        Trs80ExpansionInterface expansion = new();

        Assert.Equal(Trs80ExpansionInterface.DriveCount, expansion.Drives.Count);
        Assert.Equal([true, false, false, false], Enumerable.Range(0, 4).Select(expansion.IsConnected));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(4)]
    public void DrivePositionsOutsideZeroToThree_ShouldBeRejected(int drive)
    {
        Trs80ExpansionInterface expansion = new();

        Assert.Throws<ArgumentOutOfRangeException>(() => expansion.SetConnected(drive, true));
        Assert.Throws<ArgumentOutOfRangeException>(() => expansion.IsConnected(drive));
        Assert.Throws<ArgumentOutOfRangeException>(() => expansion.Insert("x.dsk", drive));
    }

    [Fact]
    public void InsertingIntoAMissingDrive_ShouldFail_AndRemovingADriveShouldTakeItsDiskAlong()
    {
        using TempDisk disk = new(0x11);
        Trs80ExpansionInterface expansion = new();

        Assert.Throws<InvalidOperationException>(() => expansion.Insert(disk.Path, 2));

        expansion.SetConnected(2, true);
        expansion.Insert(disk.Path, 2);
        Assert.True(expansion.Drives[2].HasDisk);

        expansion.SetConnected(2, false);
        Assert.False(expansion.Drives[2].HasDisk);
        expansion.SetConnected(2, true);
        Assert.False(expansion.Drives[2].HasDisk);
    }

    [Theory]
    [InlineData(0, 0x01)]
    [InlineData(1, 0x02)]
    [InlineData(2, 0x04)]
    [InlineData(3, 0x08)]
    public void EachSelectBit_ShouldReadItsOwnDisk(int drive, int select)
    {
        TempDisk[] disks = [new(0xA0), new(0xA1), new(0xA2), new(0xA3)];
        try
        {
            Trs80ExpansionInterface expansion = new();
            for (int i = 0; i < 4; i++)
            {
                expansion.SetConnected(i, true);
                expansion.Insert(disks[i].Path, i);
            }

            expansion.Advance(1);
            expansion.Write(0, (byte)select);
            expansion.Write(0x0E, 0);
            expansion.Write(0x0C, 0x88);

            Assert.Equal((byte)(0xA0 + drive), FirstByte(expansion));
        }
        finally
        {
            foreach (TempDisk disk in disks)
            {
                disk.Dispose();
            }
        }
    }

    [Fact]
    public void EmptyDriveZero_ShouldNotHideTheStatusOfAnotherSelectedDrive()
    {
        using TempDisk disk = new(0x55);
        Trs80ExpansionInterface expansion = new();
        expansion.SetConnected(1, true);
        expansion.Insert(disk.Path, 1);
        expansion.Advance(1);

        Assert.Equal(0xFF, expansion.Read(0x0C)); // drive 0 selected and empty: the ROM goes on to BASIC

        expansion.Write(0, 0x02);
        Assert.NotEqual(0xFF, expansion.Read(0x0C));
        expansion.Write(0x0E, 0); // sector 0
        expansion.Write(0x0C, 0x88);
        Assert.Equal(0x55, FirstByte(expansion));
    }

    [Fact]
    public void WithoutInterface_ThereShouldBeNoDiskRegistersAndNoClockInterrupt()
    {
        using TempDisk disk = new(0x77);
        Trs80ExpansionInterface expansion = new();
        expansion.Insert(disk.Path);
        Trs80Machine trs = Trs80Machine.Create(Trs80DemoRom.Create(), 16, disk: expansion, expansionInterface: false);

        Trs80MachineTests.Run(trs, 200_000);

        Assert.False(trs.HasExpansionInterface);
        Assert.False(expansion.InterruptRequest);
        for (int address = 0x37E0; address <= 0x37EF; address++)
        {
            Assert.Equal(0xFF, trs.Machine.Bus.Read((uint)address));
        }
    }

    [Theory]
    [InlineData(32)]
    [InlineData(48)]
    public void WithoutInterface_ThereShouldBeNoRoomForMoreThan16Kb(int ramKb) => Assert.Throws<ArgumentOutOfRangeException>(
        () => Trs80Machine.Create(Trs80DemoRom.Create(), ramKb, expansionInterface: false));

    [Fact]
    public void WithoutInterface_SixteenKbShouldBeTheWholeMemory()
    {
        Trs80Machine trs = Trs80Machine.Create(Trs80DemoRom.Create(), 16, expansionInterface: false);

        trs.Machine.Bus.Write(0x7FFF, 0x42);
        trs.Machine.Bus.Write(0x8000, 0x42);

        Assert.Equal(0x42, trs.Machine.Bus.Read(0x7FFF));
        Assert.Equal(0xFF, trs.Machine.Bus.Read(0x8000));
    }

    private static byte FirstByte(Trs80ExpansionInterface expansion)
    {
        for (int cycles = 0; cycles < 50_000; cycles += 10)
        {
            expansion.Advance(10);
            if ((expansion.Read(0x0C) & 0x02) != 0)
            {
                return expansion.Read(0x0F);
            }
        }

        throw new InvalidOperationException("No data from the drive.");
    }

    private sealed class TempDisk : IDisposable
    {
        public TempDisk(byte firstByte)
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"trs80-ei-{Guid.NewGuid():N}.dsk");
            byte[] image = new byte[35 * 2560];
            image[0] = firstByte;
            File.WriteAllBytes(Path, image);
        }

        public string Path { get; }

        public void Dispose() => File.Delete(Path);
    }
}
