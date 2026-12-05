using System.ComponentModel;
using System.Globalization;
using System.Text;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions.Media;
using WpfApp4.Emu.Media.Commodore;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Modules.Media.Tests;

public sealed class MediaViewModelTests
{
    private sealed class CustomDummyFormat : IMediaFormat
    {
        public string Id => "dummy";
        public string Name => "DUMMY";
        public string System => "Custom Retro";
        public MediaKind Kind => MediaKind.Disk;
        public IReadOnlyList<string> Extensions => [".dmy"];

        public int Probe(string fileName, ReadOnlySpan<byte> data) =>
            fileName.EndsWith(".dmy", StringComparison.OrdinalIgnoreCase) ? 90 : 0;

        public IMediaImage Open(string fileName, byte[] data) => new DummyImage(fileName, data);

        private sealed class DummyImage(string fileName, byte[] data) : IMediaImage
        {
            public string FormatName => "DUMMY";
            public string System => "Custom Retro";
            public MediaKind Kind => MediaKind.Disk;
            public string Title => fileName;
            public IReadOnlyList<KeyValuePair<string, string>> Properties { get; } = [new("Size", $"{data.Length} B")];
            public IReadOnlyList<MediaEntry> Entries { get; } = [new MediaEntry(0, "README.TXT", "TXT", data.Length, "Custom")];
            public DiskGeometryInfo? Geometry => null;
            public IReadOnlyList<TapeSegment> Segments => [];
            public SectorInfo GetSector(int side, int track, int sector) => new(SectorState.Unknown);
            public ReadOnlyMemory<byte> ReadSector(int side, int track, int sector) => ReadOnlyMemory<byte>.Empty;
            public ReadOnlyMemory<byte> ReadEntry(MediaEntry entry) => data;
            public MediaPreview Preview(MediaEntry entry) => new(entry.Name, Encoding.ASCII.GetString(data), "ASCII", data);
            public IReadOnlyList<(int Side, int Track, int Sector)> SectorsOf(MediaEntry entry) => [];
        }
    }

    private static MediaFormatRegistry CreateDefaultRegistry() => new(
    [
        new D64MediaFormat(),
        new D71MediaFormat(),
        new D81MediaFormat(),
        new G64MediaFormat(),
        new T64MediaFormat(),
        new CbmTapMediaFormat(),
        new P00MediaFormat()
    ]);

    [Fact]
    public void CreateBlankD64_ImportBasicPrg_AndDeleteEntry_WorksEndToEnd()
    {
        MediaViewModel vm = new(CreateDefaultRegistry(), new StubLocalizationService(), new NoProgramMounts());

        Assert.True(vm.CreateBlankD64("TEST DISK"));
        Assert.True(vm.HasImage);
        Assert.True(vm.CanEditImage);
        Assert.Empty(vm.Entries);

        // Minimal C64 BASIC V2 PRG: load addr $0801 + "10 PRINT \"HI\""
        byte[] basicPrg =
        [
            0x01, 0x08,             // Load address $0801
            0x0E, 0x08,             // Next line pointer $080E
            0x0A, 0x00,             // Line 10
            0x99,                   // PRINT token
            0x20, 0x22, 0x48, 0x49, 0x22, //  "HI"
            0x00,                   // End of line
            0x00, 0x00              // End of program
        ];

        Assert.True(vm.ImportPrgToCurrentD64("HELLO", basicPrg));
        MediaEntry entry = Assert.Single(vm.Entries);
        Assert.Equal("HELLO", entry.Name);
        Assert.Equal("PRG", entry.Type);
        Assert.NotNull(vm.SelectedEntry);
        Assert.Contains("10 PRINT \"HI\"", vm.PreviewText, StringComparison.Ordinal);
        Assert.Contains("01 08 0E 08", vm.HexDumpText, StringComparison.Ordinal);
        Assert.Contains("T", vm.SectorsSummaryText, StringComparison.Ordinal);

        vm.DeleteSelectedEntryCommand.Execute(null);
        Assert.Empty(vm.Entries);
    }

    [Fact]
    public void MediaFormatRegistry_SupportsPluggingInCustomFormatsWithoutChangingViewModel()
    {
        MediaFormatRegistry registry = new([new D64MediaFormat(), new CustomDummyFormat()]);
        MediaViewModel vm = new(registry, new StubLocalizationService(), new NoProgramMounts());

        Assert.Contains("DUMMY (.dmy)", vm.SupportedFormatsSummary, StringComparison.Ordinal);

        byte[] payload = "HELLO RETRO"u8.ToArray();
        Assert.True(vm.LoadImageBytes("sample.dmy", payload));
        Assert.True(vm.HasImage);
        Assert.False(vm.CanEditImage);
        Assert.Single(vm.Entries);
        Assert.Equal("HELLO RETRO", vm.PreviewText);
    }

    [Fact]
    public void FileDropBehavior_And_DropFilesCommand_OpenDroppedImage()
    {
        Exception? threadError = null;
        Thread sta = new(() =>
        {
            try
            {
                MediaFormatRegistry registry = new([new D64MediaFormat(), new CustomDummyFormat()]);
                MediaViewModel vm = new(registry, new StubLocalizationService(), new NoProgramMounts());
                System.Windows.Controls.Border target = new();
                Assert.False(target.AllowDrop);

                Behaviors.FileDropBehavior.SetDropCommand(target, vm.DropFilesCommand);
                Assert.True(target.AllowDrop);
                Assert.Same(vm.DropFilesCommand, Behaviors.FileDropBehavior.GetDropCommand(target));

                string tempDmy = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"wpfapp4-drop-{Guid.NewGuid():N}.dmy");
                try
                {
                    System.IO.File.WriteAllBytes(tempDmy, "HELLO RETRO"u8.ToArray());
                    vm.DropFilesCommand.Execute(new[] { tempDmy });

                    Assert.True(vm.HasImage);
                    Assert.Single(vm.Entries);
                    Assert.Equal("HELLO RETRO", vm.PreviewText);
                }
                finally
                {
                    if (System.IO.File.Exists(tempDmy))
                    {
                        System.IO.File.Delete(tempDmy);
                    }
                }

                Behaviors.FileDropBehavior.SetDropCommand(target, null);
                Assert.False(target.AllowDrop);
            }
            catch (Exception ex)
            {
                threadError = ex;
            }
        });
        sta.SetApartmentState(ApartmentState.STA);
        sta.Start();
        sta.Join();

        Assert.Null(threadError);
    }
}
