using System.ComponentModel;
using System.Globalization;
using System.IO;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions.Media;
using WpfApp4.Emu.Media.Pc;
using WpfApp4.Modules.Media.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Modules.Media.Tests;

internal sealed class StubLocalizationService : ILocalizationService
{
    public CultureInfo CurrentCulture => CultureInfo.InvariantCulture;
    public string this[string key] => key;
    public event EventHandler<CultureInfo>? LanguageChanged { add { } remove { } }
    public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
    public string GetString(string key) => key;
    public string Format(string key, params object[] args) =>
        string.Create(CultureInfo.InvariantCulture, $"{key}:{string.Join(',', args)}");
    public string GetThemeDisplayName(AppTheme theme) => theme.ToString();
    public void SetLanguage(string cultureName) { }
}

internal sealed class NoProgramMounts : IProgramMountLocator
{
    public ProgramMountTarget? Find() => null;
}

internal sealed class FixedProgramMounts(ProgramMountTarget target) : IProgramMountLocator
{
    public ProgramMountTarget? Find() => target;
}

internal sealed class FakeProgramDisk : IEmulatorProgramDiskController
{
    public string? ProgramDiskError { get; set; }

    public bool Accept { get; set; } = true;

    public string? Name { get; private set; }

    public byte[]? Data { get; private set; }

    public bool InsertProgramDisk(string name, ReadOnlyMemory<byte> prg)
    {
        Name = name;
        Data = prg.ToArray();
        return Accept;
    }
}

internal sealed class FakeC64 : IEmulatorRuntimeController
{
    public string MachineId => "c64";

    public bool IsPoweredOn { get; set; } = true;

    public bool IsRunning => false;

    public List<string> Typed { get; } = [];

    public EmulatorRuntimeStatus GetStatus() => new("c64", "Commodore 64", false, null, null, null, null, IsPoweredOn);

    public bool PowerOn() => true;

    public bool PowerOff() => true;

    public bool Start() => true;

    public bool Stop() => true;

    public bool InsertDisk(string filePath, int driveIndex = 0) => true;

    public bool EjectDisk(int driveIndex = 0) => true;

    public bool LoadTape(string filePath) => true;

    public bool TapeControl(string action) => true;

    public bool SendText(string text)
    {
        Typed.Add(text);
        return true;
    }

    public bool Reset() => true;
}

/// <summary>Probes files with the given extension and opens the image it is given.</summary>
internal sealed class FakeFormat(string extension, IMediaImage image) : IMediaFormat
{
    public string Id => "fake";
    public string Name => "FAKE";
    public string System => "Test";
    public MediaKind Kind => image.Kind;
    public IReadOnlyList<string> Extensions => [extension];

    public int Probe(string fileName, ReadOnlySpan<byte> data) =>
        fileName.EndsWith(extension, StringComparison.OrdinalIgnoreCase) ? 90 : 0;

    public IMediaImage Open(string fileName, byte[] data) => image;
}

/// <summary>A small disk (tracks 1-2, four sectors each) or a two-segment tape, with one PRG entry.</summary>
internal sealed class FakeImage : IMediaImage
{
    private readonly bool _tape;

    public FakeImage(bool tape = false, string entryType = "PRG")
    {
        _tape = tape;
        Entries = tape
            ? [new MediaEntry(0, "BLOCK1", "dane", 10), new MediaEntry(1, "BLOCK2", "dane", 20)]
            : [new MediaEntry(0, "HELLO", entryType, 7)];
    }

    public string FormatName => "FAKE";
    public string System => "Test";
    public string Title => "test";
    public MediaKind Kind => _tape ? MediaKind.Tape : MediaKind.Disk;
    public IReadOnlyList<KeyValuePair<string, string>> Properties { get; } = [];
    public IReadOnlyList<MediaEntry> Entries { get; }
    public DiskGeometryInfo? Geometry => _tape ? null : new DiskGeometryInfo(2, 1, 256, static (_, _) => 4, FirstTrack: 1);
    public IReadOnlyList<TapeSegment> Segments => _tape
        ? [new TapeSegment(TimeSpan.Zero, TimeSpan.FromSeconds(2), "leader"), new TapeSegment(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(3), "dane")]
        : [];

    public SectorInfo GetSector(int side, int track, int sector) =>
        track == 1 && sector == 0 ? new SectorInfo(SectorState.Used, 0) : new SectorInfo(SectorState.Free);

    public IReadOnlyList<(int Side, int Track, int Sector)> SectorsOf(MediaEntry entry) =>
        _tape ? [] : [(0, 1, 0), (0, 1, 1)];

    public ReadOnlyMemory<byte> ReadSector(int side, int track, int sector) => new byte[] { (byte)track, (byte)sector, 0x41 };

    public ReadOnlyMemory<byte> ReadEntry(MediaEntry entry) => "PAYLOAD"u8.ToArray();

    public MediaPreview Preview(MediaEntry entry) => new(entry.Name, string.Empty, string.Empty, ReadEntry(entry));
}

public sealed class MediaBrowserControllerTests
{
    private static MediaViewModel CreateViewModel(IProgramMountLocator? mounts = null, bool tape = false, string entryType = "PRG") =>
        new(new MediaFormatRegistry([new FakeFormat(".tst", new FakeImage(tape, entryType))]), new StubLocalizationService(), mounts ?? new NoProgramMounts());

    private static (MediaViewModel Vm, FakeProgramDisk Disk, FakeC64 Machine) CreateMountable(bool poweredOn = true)
    {
        FakeProgramDisk disk = new();
        FakeC64 machine = new() { IsPoweredOn = poweredOn };
        MediaViewModel vm = CreateViewModel(new FixedProgramMounts(new ProgramMountTarget(machine, disk)));
        Assert.True(vm.LoadImageBytes("disk.tst", [1, 2, 3]));
        return (vm, disk, machine);
    }

    [Fact]
    public void SelectSector_ShowsStateOwnerAndHexOfTheSector()
    {
        MediaViewModel vm = CreateViewModel();
        Assert.True(vm.LoadImageBytes("disk.tst", [1]));

        Assert.True(vm.SelectSector(0, 1, 0));

        Assert.Equal((0, 1, 0), vm.SelectedSector);
        Assert.Contains("Media_SectorInfoFormat:0,1,0", vm.SectorInfoText, StringComparison.Ordinal);
        Assert.Contains("Media_SectorOwnerFormat:HELLO", vm.SectorInfoText, StringComparison.Ordinal);
        Assert.Contains("01 00 41", vm.SectorHexText, StringComparison.Ordinal);
        Assert.Equal("HELLO", vm.SelectedEntry?.Name);
    }

    [Theory]
    [InlineData(0, 3, 0)]
    [InlineData(0, 1, 4)]
    [InlineData(1, 1, 0)]
    public void SelectSector_OutsideTheGeometry_ReturnsFalse(int side, int track, int sector)
    {
        MediaViewModel vm = CreateViewModel();
        Assert.True(vm.LoadImageBytes("disk.tst", [1]));

        Assert.False(vm.SelectSector(side, track, sector));
        Assert.Null(vm.SelectedSector);
    }

    [Fact]
    public void SelectedEntry_MarksItsSectorsOnTheMap()
    {
        MediaViewModel vm = CreateViewModel();
        Assert.True(vm.LoadImageBytes("disk.tst", [1]));

        Assert.Equal(2, vm.Highlight.Count);
        Assert.True(vm.IsDisk);
        Assert.False(vm.IsTape);
    }

    [Fact]
    public void Tape_SelectSegment_SelectsTheEntryWithThatNumber()
    {
        MediaViewModel vm = CreateViewModel(tape: true);
        Assert.True(vm.LoadImageBytes("tape.tst", [1]));

        Assert.True(vm.IsTape);
        Assert.True(vm.HasSegments);
        Assert.True(vm.SelectSegment(1));
        Assert.Equal(1, vm.SelectedSegmentIndex);
        Assert.Equal("BLOCK2", vm.SelectedEntry?.Name);
        Assert.False(vm.SelectSegment(5));
    }

    [Fact]
    public void GetState_ReportsImageEntriesSupportedExtensionsAndSelectedSector()
    {
        MediaViewModel vm = CreateViewModel();
        Assert.True(vm.LoadImageBytes("disk.tst", [1]));
        Assert.True(vm.SelectSector(0, 1, 0));

        MediaBrowserState state = vm.GetState();

        Assert.True(state.IsOpen);
        Assert.Equal("disk.tst", state.FileName);
        Assert.Equal(1, state.EntryCount);
        Assert.Equal(0, state.SelectedEntryIndex);
        Assert.Contains(".tst", state.SupportedExtensions);
        Assert.NotNull(state.Sector);
        Assert.Equal("Used", state.Sector!.State);
        Assert.Equal("HELLO", state.Sector.Owner);
    }

    [Fact]
    public void GetState_WithoutImage_ReportsClosed()
    {
        MediaBrowserState state = CreateViewModel().GetState();

        Assert.False(state.IsOpen);
        Assert.Empty(state.Entries);
        Assert.Null(state.Sector);
    }

    [Fact]
    public void SelectPartition_OnAnImageWithoutPartitions_LeavesTheImageAsItWas()
    {
        MediaViewModel vm = CreateViewModel();
        Assert.True(vm.LoadImageBytes("disk.tst", [1]));

        Assert.False(vm.SelectPartition(1));

        Assert.True(vm.HasImage);
        Assert.Equal(0, vm.Partition);
        Assert.False(vm.HasPartitions);
    }

    [Fact]
    public void MountProgram_PutsThePrgOnDrive8AndTypesLoadAndRun()
    {
        (MediaViewModel vm, FakeProgramDisk disk, FakeC64 machine) = CreateMountable();

        Assert.True(vm.MountProgram(run: true));

        Assert.Equal("HELLO", disk.Name);
        Assert.Equal("PAYLOAD"u8.ToArray(), disk.Data);
        string typed = Assert.Single(machine.Typed);
        Assert.Equal("LOAD\"*\",8,1\nRUN\n", typed);
    }

    [Fact]
    public void MountProgram_WithoutRun_DoesNotType()
    {
        (MediaViewModel vm, FakeProgramDisk disk, FakeC64 machine) = CreateMountable();

        Assert.True(vm.MountProgram(run: false));

        Assert.NotNull(disk.Name);
        Assert.Empty(machine.Typed);
    }

    [Fact]
    public void MountProgram_MachineOff_RefusesAndDoesNotMount()
    {
        (MediaViewModel vm, FakeProgramDisk disk, _) = CreateMountable(poweredOn: false);

        Assert.False(vm.MountProgram(run: true));

        Assert.Null(disk.Name);
    }

    [Fact]
    public void MountProgram_NonPrgEntry_IsRefused()
    {
        FakeProgramDisk disk = new();
        MediaViewModel vm = CreateViewModel(new FixedProgramMounts(new ProgramMountTarget(new FakeC64(), disk)), entryType: "TXT");
        Assert.True(vm.LoadImageBytes("disk.tst", [1]));

        Assert.False(vm.MountProgram(run: true));
        Assert.Null(disk.Name);
    }

    [Fact]
    public void MountProgram_NoMachineCanTakeIt_IsRefused()
    {
        MediaViewModel vm = CreateViewModel();
        Assert.True(vm.LoadImageBytes("disk.tst", [1]));

        Assert.False(vm.MountProgram(run: true));
    }

    [Fact]
    public void MountProgram_DiskRefusesTheProgram_ReturnsItsError()
    {
        FakeProgramDisk disk = new() { Accept = false, ProgramDiskError = "refused" };
        MediaViewModel vm = CreateViewModel(new FixedProgramMounts(new ProgramMountTarget(new FakeC64(), disk)));
        Assert.True(vm.LoadImageBytes("disk.tst", [1]));

        Assert.False(vm.MountProgram(run: true));
        Assert.Equal("refused", vm.StatusMessage);
    }

    [Fact]
    public void ExtractSelected_WritesTheEntryToTheFile()
    {
        MediaViewModel vm = CreateViewModel();
        Assert.True(vm.LoadImageBytes("disk.tst", [1]));
        string path = Path.Combine(Path.GetTempPath(), $"media-browser-{Guid.NewGuid():N}.prg");
        try
        {
            Assert.True(vm.ExtractSelected(path));
            Assert.Equal("PAYLOAD"u8.ToArray(), File.ReadAllBytes(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void OpenFile_ReadsTheImageFromDisk()
    {
        MediaViewModel vm = CreateViewModel();
        string path = Path.Combine(Path.GetTempPath(), $"media-browser-{Guid.NewGuid():N}.tst");
        File.WriteAllBytes(path, [1, 2, 3]);
        try
        {
            Assert.True(vm.OpenFile(path));
            Assert.Equal(Path.GetFileName(path), vm.GetState().FileName);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void MbrPartitionTable_ListsTheNonEmptyEntries()
    {
        byte[] mbr = new byte[512];
        mbr[0x1FE] = 0x55;
        mbr[0x1FF] = 0xAA;
        int entry = 0x1BE + (2 * 16);
        mbr[entry + 4] = 0x06;
        BitConverter.GetBytes(2048u).CopyTo(mbr, entry + 8);
        BitConverter.GetBytes(1000u).CopyTo(mbr, entry + 12);

        IReadOnlyList<HddMediaFormat.Partition> partitions = HddMediaFormat.ReadPartitions(mbr);

        HddMediaFormat.Partition partition = Assert.Single(partitions);
        Assert.Equal(3, partition.Number);
        Assert.Equal(0x06, partition.Type);
        Assert.Equal(2048, partition.StartLba);
        Assert.Equal(1000, partition.Sectors);
        Assert.True(partition.IsFat);
    }

    [Fact]
    public void MbrPartitionTable_WithoutSignature_ListsNothing()
    {
        Assert.Empty(HddMediaFormat.ReadPartitions(new byte[512]));
    }
}
