using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Tests.Devices;

/// <summary>Dyskietki PC: zapis ostatniego sektora przez DMA do pliku obrazu.</summary>
public sealed class PcFloppyImageSizesTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"pc-floppy-{Guid.NewGuid():N}.img");
    private readonly List<byte> _dmaBytes = [];
    private int _irqs;

    public void Dispose()
    {
        if (File.Exists(_path)) File.Delete(_path);
        if (File.Exists(_path + ".bak")) File.Delete(_path + ".bak");
    }

    /// <summary>DMA kanału 2 podaje bajty 5Ah; sektor 512 B ma się zapisać w obrazie.</summary>
    private sealed class Dma(PcFloppyImageSizesTests t) : IFdcDma
    {
        private int _count;

        public bool Write(byte value, out bool terminalCount)
        {
            terminalCount = false;
            return false;
        }

        public bool Read(out byte value, out bool terminalCount)
        {
            value = 0x5A;
            terminalCount = ++_count >= 512;
            t._dmaBytes.Add(value);
            return true;
        }
    }

    [Theory]
    [InlineData("ibm-160", 39, 0, 8)]
    [InlineData("ibm-180", 39, 0, 9)]
    [InlineData("ibm-320", 39, 1, 8)]
    [InlineData("ibm-360", 39, 1, 9)]
    [InlineData("ibm-720", 79, 1, 9)]
    [InlineData("ibm-1200", 79, 1, 15)]
    [InlineData("ibm-1440", 79, 1, 18)]
    public void WriteData_ShouldStoreLastSectorInImageOfThatSize(string formatId, int cylinder, int head, int sector)
    {
        var format = FloppyFormats.IbmPc.Single(f => f.Id == formatId);
        File.WriteAllBytes(_path, new byte[format.ImageSize]);
        var fdc = new Fdc765(new Dma(this), () => _irqs++, 4_772_727, atCompatible: false);
        var drive = new FloppyDrive(fdc, 0, "A", FloppyFormats.IbmPc);
        drive.Insert(_path, writable: true);
        Assert.Equal(formatId, drive.Format!.Id);
        Assert.True(drive.IsWritable);

        fdc.Out(0x3F2, 0x1C); // silnik i napęd A:
        fdc.Advance(1);
        Command(fdc, 0x0F, 0x00, (byte)cylinder); // SEEK na ostatni cylinder
        fdc.Advance(1_000_000);
        Command(fdc, 0x08);
        Result(fdc, 2);

        _dmaBytes.Clear();
        Command(fdc, 0x45, (byte)(head << 2), (byte)cylinder, (byte)head, (byte)sector, 2, (byte)sector, 0x2A, 0xFF); // WRITE DATA MFM
        fdc.Advance(1_000_000);
        Assert.Equal(0, Result(fdc, 7)[0] & 0xC0); // normalne zakończenie

        var geometry = format.Geometry;
        var offset = ((cylinder * geometry.Sides + head) * geometry.SectorsPerTrack + sector - 1) * 512;
        var bytes = File.ReadAllBytes(_path);
        Assert.Equal(format.ImageSize, bytes.Length);
        Assert.All(bytes.AsSpan(offset, 512).ToArray(), value => Assert.Equal(0x5A, value));
        Assert.Equal(0, bytes[offset - 1]); // poprzedni sektor nietknięty
        var reopened = RawDiskImage.Open(_path, geometry);
        Assert.All(reopened.ReadSector(cylinder, head, sector).ToArray(), value => Assert.Equal(0x5A, value));
    }

    private static void Command(Fdc765 fdc, params byte[] bytes) { foreach (var value in bytes) fdc.Out(0x3F5, value); }
    private static byte[] Result(Fdc765 fdc, int count) => Enumerable.Range(0, count).Select(_ => fdc.In(0x3F5)).ToArray();
}
