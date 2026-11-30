using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Machines.Commodore;
using System.Text;
using Xunit;

namespace WpfApp4.Emu.Tests.Machines;

/// <summary>The HLE SAVE path: a name or a chain the DOS cannot write is a drive error, never an exception, and the image stays as it was.</summary>
public sealed class C64DiskDriveSaveTests
{
    private const int ZeroPage = 0xFB;
    private const int NamePointer = 0x0200;
    private const int StartAddress = 0x0801;

    private sealed class FakeCpu : IDebuggableCpu
    {
        private readonly Dictionary<string, long> _registers = new() { ["A"] = ZeroPage, ["X"] = 0x10, ["Y"] = 0x08, ["P"] = 0, ["SP"] = 0xFD };

        public string Name => "fake";
        public long TotalCycles => 0;
        public bool Halted => false;
        public uint ProgramCounter => 0;
        public IReadOnlyList<RegisterValue> Registers => [];
        public long GetRegister(string name) => _registers[name];
        public void SetRegister(string name, long value) => _registers[name] = value;
        public void Reset() { }
        public CpuStepResult Step() => new(0, false);
        public CpuSnapshot Capture() => throw new NotSupportedException();
        public void Restore(CpuSnapshot snapshot) => throw new NotSupportedException();
    }

    private sealed class FakeBus : IC64LoaderBus
    {
        public byte[] Memory { get; } = new byte[0x10000];

        public byte Read(uint address) => Memory[address & 0xFFFF];

        public void LoadRam(int start, ReadOnlySpan<byte> data) => data.CopyTo(Memory.AsSpan(start));
    }

    /// <summary>A SAVE call of device 8 for <paramref name="name"/>, saving $0801 to $0810 (the KERNAL entry state).</summary>
    private static (FakeCpu Cpu, FakeBus Bus) SaveCall(string name)
    {
        var cpu = new FakeCpu();
        var bus = new FakeBus();
        bus.Memory[0xBA] = 8;
        bus.Memory[0xB7] = (byte)name.Length;
        bus.Memory[0xBB] = NamePointer & 0xFF;
        bus.Memory[0xBC] = NamePointer >> 8;
        Encoding.ASCII.GetBytes(name).CopyTo(bus.Memory, NamePointer);
        bus.Memory[ZeroPage] = StartAddress & 0xFF;
        bus.Memory[ZeroPage + 1] = StartAddress >> 8;
        for (var i = 0; i < 0x0F; i++) bus.Memory[StartAddress + i] = (byte)i;
        bus.Memory[0x1FE] = 0x00; // return address of the caller
        bus.Memory[0x1FF] = 0x80;
        return (cpu, bus);
    }

    private static string NewDisk(Action<D64Image> prepare)
    {
        var path = Path.Combine(Path.GetTempPath(), $"cbm-save-{Guid.NewGuid():N}.d64");
        var image = D64Image.CreateBlank();
        prepare(image);
        image.Save(path);
        return path;
    }

    private static int SectorOffset(int track, int sector)
    {
        var precedingSectors = 0;
        for (var current = 1; current < track; current++) precedingSectors += D64Image.SectorsIn(current);
        return (precedingSectors + sector) * D64Image.SectorSize;
    }

    [Fact]
    public void SaveOverAFileChangedOutsideLeavesItAloneAndCarriesOnInANewFile()
    {
        var path = NewDisk(image => image.WriteFile("OLD", [1, 2, 3], D64Image.FileType.Seq));
        var conflicts = new List<(string Changed, string Written)>();
        void Record(string changed, string written)
        {
            if (changed == Path.GetFullPath(path)) conflicts.Add((changed, written));
        }

        MediaFileVersion.ChangedOutside += Record;
        try
        {
            var drive = new C64DiskDrive();
            drive.Insert(path, writable: true);
            var outside = D64Image.Open(path);
            outside.WriteFile("OUTSIDE", [9, 9], D64Image.FileType.Seq);
            outside.Save(path); // another program, while the disk is in the drive
            var changed = File.ReadAllBytes(path);

            var (cpu, bus) = SaveCall("FIRST");
            Assert.True(drive.TrySave(cpu, bus));

            Assert.Equal(changed, File.ReadAllBytes(path));
            var written = Assert.Single(conflicts).Written;
            Assert.Equal(written, drive.ImagePath);
            Assert.Contains(".conflict-", written, StringComparison.Ordinal);
            Assert.Equal(["FIRST", "OLD"], D64Image.Open(written).DirectoryEntries().Select(e => Encoding.ASCII.GetString(e.Name).TrimEnd('\u00a0', '?', '\0')).Order());

            (cpu, bus) = SaveCall("SECOND");
            Assert.True(drive.TrySave(cpu, bus));

            Assert.Single(conflicts); // the new file is the drive's own from here on
            Assert.Equal(3, D64Image.Open(written).DirectoryEntries().Count);
            Assert.Equal(changed, File.ReadAllBytes(path));
        }
        finally
        {
            MediaFileVersion.ChangedOutside -= Record;
            foreach (var file in Directory.GetFiles(Path.GetTempPath(), Path.GetFileNameWithoutExtension(path) + "*")) File.Delete(file);
        }
    }

    [Fact]
    public void SectorWriteOverAnImageChangedOutsideGoesToACopyOfTheDrivesDisk()
    {
        var path = Path.Combine(Path.GetTempPath(), $"raw-{Guid.NewGuid():N}.dsk");
        try
        {
            File.WriteAllBytes(path, new byte[4 * 256]);
            var image = RawDiskImage.Open(path, new DiskGeometry(1, 1, 4, 256), writable: true);
            var outside = new byte[4 * 256];
            outside[3 * 256] = 0x99;
            File.WriteAllBytes(path, outside);

            image.WriteSector(0, 0, image.FirstSector, Enumerable.Repeat((byte)0x42, 256).ToArray());

            Assert.Equal(outside, File.ReadAllBytes(path));
            Assert.NotEqual(Path.GetFullPath(path), image.FilePath);
            var copy = File.ReadAllBytes(image.FilePath);
            Assert.Equal((0x42, 0x00), (copy[0], copy[3 * 256])); // the drive's disk, not the outside one
        }
        finally
        {
            foreach (var file in Directory.GetFiles(Path.GetTempPath(), Path.GetFileNameWithoutExtension(path) + "*")) File.Delete(file);
        }
    }

    [Fact]
    public void SaveOfAFileNamedWithOnlyPunctuationReportsSyntaxErrorAndLeavesTheImageAlone()
    {
        var path = NewDisk(image => image.WriteFile("OLD", [1, 2, 3], D64Image.FileType.Seq));
        try
        {
            var before = File.ReadAllBytes(path);
            var drive = new C64DiskDrive();
            drive.Insert(path, writable: true);
            var (cpu, bus) = SaveCall("!!!");

            Assert.True(drive.TrySave(cpu, bus));

            Assert.Equal(33, cpu.GetRegister("A"));
            Assert.NotEqual(0, cpu.GetRegister("P") & 0x01); // carry set: the KERNAL reports an error
            Assert.Equal(before, File.ReadAllBytes(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ReplacingAFileWhoseChainIsCorruptReportsWriteErrorAndLeavesTheImageAlone()
    {
        var path = NewDisk(image => image.WriteFile("OLD", [1, 2, 3], D64Image.FileType.Seq));
        try
        {
            var bytes = File.ReadAllBytes(path);
            bytes[SectorOffset(18, 1) + 3] = 99; // the first block of OLD lies off the disk
            File.WriteAllBytes(path, bytes);
            var before = File.ReadAllBytes(path);
            var drive = new C64DiskDrive();
            drive.Insert(path, writable: true);
            var (cpu, bus) = SaveCall("@OLD");

            Assert.True(drive.TrySave(cpu, bus));

            Assert.Equal(25, cpu.GetRegister("A"));
            Assert.Equal(before, File.ReadAllBytes(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void SaveOfANewNameStoresAPrgAndReportsOk()
    {
        var path = NewDisk(_ => { });
        try
        {
            var drive = new C64DiskDrive();
            drive.Insert(path, writable: true);
            var (cpu, bus) = SaveCall("NEW");

            Assert.True(drive.TrySave(cpu, bus));

            Assert.Equal(0, cpu.GetRegister("A"));
            Assert.Equal(0, cpu.GetRegister("P") & 0x01);
            var entry = D64Image.Open(path).Find("NEW"u8);
            Assert.NotNull(entry);
            var stored = D64Image.Open(path).ReadFile(entry);
            Assert.Equal(0x01, stored[0]);
            Assert.Equal(0x08, stored[1]);
            Assert.Equal(17, stored.Length);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
