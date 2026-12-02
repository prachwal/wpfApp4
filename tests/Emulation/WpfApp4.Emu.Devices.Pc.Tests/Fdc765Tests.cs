using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Tests.Devices;

public sealed class Fdc765Tests : IDisposable
{
    private readonly string _path = Path.GetTempFileName();
    private readonly List<byte> _memory = [];
    private int _irqs, _dmaLimit = 512, _dmaReadCount;
    private readonly Fdc765 _fdc;
    private readonly FloppyDrive _drive;

    public Fdc765Tests()
    {
        var image = new byte[368_640]; // 360 KB: 40 x 2 x 9 x 512
        for (var i = 0; i < image.Length; i++) image[i] = (byte)(i / 512 % 251);
        File.WriteAllBytes(_path, image);
        _fdc = new Fdc765(new Dma(this), () => _irqs++, 4_772_727);
        _drive = new FloppyDrive(_fdc, 0, "A", FloppyFormats.IbmPc);
    }

    public void Dispose() => File.Delete(_path);

    private sealed class Dma(Fdc765Tests t) : IFdcDma
    {
        public bool Write(byte value, out bool terminalCount)
        {
            t._memory.Add(value);
            terminalCount = t._memory.Count >= t._dmaLimit;
            return true;
        }

        public bool Read(out byte value, out bool terminalCount) { value = 0x5A; terminalCount = ++t._dmaReadCount >= t._dmaLimit; return true; }
    }

    private void Command(params byte[] bytes) { foreach (var b in bytes) _fdc.Out(0x3F5, b); }
    private void Run() => _fdc.Advance(1_000_000);
    private byte[] Result(int count) => Enumerable.Range(0, count).Select(_ => _fdc.In(0x3F5)).ToArray();

    [Fact]
    public void AfterPowerOn_MotorOnWriteDoesNotRaiseResetIrq()
    {
        // Bochs BIOS nie czeka na przerwanie wyjścia z resetu: DOR=0Ch po resecie sprzętowym, jak w Bochs.
        _fdc.Out(0x3F2, 0x2D);
        Assert.Equal(0, _irqs);
        Assert.Equal(0x80, _fdc.In(0x3F4));
    }

    [Fact]
    public void ResetRaisesIrq_AndSenseInterruptReportsEachDrive()
    {
        _fdc.Out(0x3F2, 0x00);
        _fdc.Out(0x3F2, 0x0C);
        Assert.Equal(1, _irqs);
        Command(0x08);
        Assert.Equal(new byte[] { 0xC0, 0x00 }, Result(2));
        Command(0x08);
        Assert.Equal(new byte[] { 0xC1, 0x00 }, Result(2));
    }

    [Fact]
    public void ReadData_ShouldTransferSectorViaDma_AndRaiseIrq()
    {
        _drive.Insert(_path, false);
        _fdc.Out(0x3F2, 0x1C);
        _fdc.Advance(1);
        _irqs = 0;

        Command(0x46, 0x00, 0, 0, 3, 2, 9, 0x2A, 0xFF); // MFM read: C0 H0 R3, N=2, EOT=9
        Assert.Equal(0x10, _fdc.In(0x3F4) & 0x10); // busy
        Run();

        Assert.Equal(1, _irqs);
        Assert.Equal(512, _memory.Count);
        Assert.All(_memory, b => Assert.Equal(2, b)); // sector index 2 on track 0 side 0 holds byte value 2
        var result = Result(7);
        Assert.Equal(0, result[0] & 0xC0); // normal termination
        Assert.Equal(0, result[1]);
    }

    [Fact]
    public void ReadData_WithoutDisk_ShouldReportNotReadyAndAbnormalTermination()
    {
        _fdc.Out(0x3F2, 0x1C);
        Command(0x46, 0x01, 0, 0, 1, 2, 9, 0x2A, 0xFF); // drive 1, bez dyskietki
        Run();
        var result = Result(7);
        Assert.Equal(0x49, result[0]); // IC=01 (abnormal), NR (bit 3), napęd 1
        Assert.Equal(0x00, result[1]); // ST1: brak ND/NW — datasheet ustawia NR w ST0
        Assert.Equal(0x00, result[2]);
    }

    [Fact]
    public void ReadData_WrapAtEndOfTrack_NonMultiTrack_ShouldKeepHeadInSt0AndResult()
    {
        _dmaLimit = int.MaxValue; // bez TC z DMA: polecenie ma dojść do końca ścieżki
        _drive.Insert(_path, false);
        _fdc.Out(0x3F2, 0x1C);
        _fdc.Advance(1);
        _irqs = 0;

        Command(0x46, 0x04, 0, 1, 9, 2, 9, 0x2A, 0xFF); // głowica 1, ostatni sektor ścieżki (R=EOT=9)
        Run();

        var result = Result(7);
        Assert.Equal(0x04, result[0]); // ST0 HD (bit 2) = 1 — głowica z komendy, nie zmieniona przez wrap
        Assert.Equal(0x00, result[1]);
        Assert.Equal(0x00, result[2]);
        Assert.Equal(1, result[3]); // C: następny cylinder
        Assert.Equal(1, result[4]); // H: bez MT zostaje 1
        Assert.Equal(1, result[5]); // R: pierwszy sektor
    }

    [Fact]
    public void ReadData_WrapAtEndOfTrack_MultiTrack_ShouldMoveFromHead1ToHead0OnNextCylinder()
    {
        _dmaLimit = int.MaxValue; // bez TC z DMA: polecenie ma dojść do końca ścieżki
        _drive.Insert(_path, false);
        _fdc.Out(0x3F2, 0x1C);
        _fdc.Advance(1);
        _irqs = 0;

        Command(0xC6, 0x04, 0, 1, 9, 2, 9, 0x2A, 0xFF); // MT, głowica 1, R=EOT=9
        Run();

        var result = Result(7);
        Assert.Equal(0x04, result[0]); // ST0 HD nadal = 1 (wybrana głowica)
        Assert.Equal(1, result[3]); // C: cylinder+1
        Assert.Equal(0, result[4]); // H: MT przechodzi 1→0
        Assert.Equal(1, result[5]);
    }

    [Fact]
    public void Read_OfOtherCylinderWithoutSeek_ShouldSeekImplicitly()
    {
        // BIOS Bochs czyta bez SEEK: kontroler ma sam ustawić głowicę (EIS=1).
        _drive.Insert(_path, false);
        _fdc.Out(0x3F2, 0x1C);
        _fdc.Advance(1);
        _memory.Clear();
        Command(0x46, 0x00, 7, 0, 1, 2, 9, 0x2A, 0xFF);
        Run();
        Assert.Equal(512, _memory.Count);
        Assert.Equal(0, Result(7)[1]);
    }

    [Fact]
    public void Seek_ThenReadFromNewCylinder()
    {
        _drive.Insert(_path, false);
        _fdc.Out(0x3F2, 0x1C);
        _fdc.Advance(1);
        Command(0x0F, 0x00, 5);
        Run();
        for (var i = 0; i < 4; i++) { Command(0x08); Result(2); } // drain reset interrupts… the last one is the seek
        _memory.Clear();
        Command(0x46, 0x00, 5, 0, 1, 2, 9, 0x2A, 0xFF);
        Run();
        Assert.Equal(512, _memory.Count);
        Assert.Equal(0, Result(7)[1]);
    }

    [Fact]
    public void ReadData_OnTrack79Of1440KbDisk_ShouldTransferSector()
    {
        var image = new byte[FloppyFormats.Ibm1440.ImageSize];
        var offset = ((79 * FloppyFormats.Ibm1440.Geometry.Sides + 1) * FloppyFormats.Ibm1440.Geometry.SectorsPerTrack + 17) * 512;
        Array.Fill(image, (byte)0xA5, offset, 512);
        File.WriteAllBytes(_path, image);
        _drive.Insert(_path, false);
        _fdc.Out(0x3F2, 0x1C);
        _fdc.Advance(1);
        Command(0x0F, 0x00, 79);
        Run();
        for (var i = 0; i < 5; i++) { Command(0x08); Result(2); }

        _memory.Clear();
        Command(0x46, 0x04, 79, 1, 18, 2, 18, 0x2A, 0xFF);
        Run();

        Assert.Equal(512, _memory.Count);
        Assert.All(_memory, value => Assert.Equal(0xA5, value));
        Assert.Equal(0, Result(7)[1]);
    }

    [Fact]
    public void ReadData_TransferDuration_ShouldMatchSelectedDataRate()
    {
        _drive.Insert(_path, false);
        _fdc.Out(0x3F2, 0x1C);
        _fdc.Advance(1);
        Command(0x46, 0x00, 0, 0, 1, 2, 1, 0x2A, 0xFF);

        _fdc.Advance(80_000);
        Assert.Equal(0, _fdc.In(0x3F4) & 0x80); // 512 B wymaga ok. 78 tys. cykli przy 250 kb/s, plus opóźnienie polecenia.
        _fdc.Advance(20_000);
        Assert.NotEqual(0, _fdc.In(0x3F4) & 0x80);
    }

    [Fact]
    public void ReadIdAndFormatTrack_WithoutDisk_ShouldReportNotReady()
    {
        _fdc.Out(0x3F2, 0x1C);
        Command(0x0A, 0x00);
        Run();
        var readId = Result(7);
        Assert.Equal(0x48, readId[0]);
        Assert.Equal(0, readId[1]);

        Command(0x0D, 0x00, 2, 15, 0x2A, 0xE5);
        Run();
        var format = Result(7);
        Assert.Equal(0x48, format[0]);
        Assert.Equal(0, format[1]);
    }

    [Fact]
    public void AtDataRateRegister_ShouldExposeDiskChangeAndTransfer1200KbImageThroughDma()
    {
        var imagePath = Path.Combine(Path.GetTempPath(), $"fdc-{Guid.NewGuid():N}.img");
        File.WriteAllBytes(imagePath, Enumerable.Repeat((byte)0xA5, (int)FloppyFormats.Ibm1200.ImageSize).ToArray());
        try
        {
            var fdc = new Fdc765(new Dma(this), () => _irqs++, 4_772_727, atCompatible: true);
            var drive = new FloppyDrive(fdc, 0, "A", FloppyFormats.IbmPcAt);
            drive.Insert(imagePath, writable: true);
            fdc.Out(0x3F2, 0x1C);
            fdc.Advance(1);
            Assert.Equal(0x80, fdc.In(0x3F7));

            foreach (var (selector, kbps) in new[] { (0, 500), (1, 300), (2, 250) })
            {
                fdc.Out(0x3F7, (byte)selector);
                Assert.Equal(kbps, fdc.DataRateKbps);
            }
            fdc.Out(0x3F7, 0);

            _memory.Clear();
            Command(fdc, 0x46, 0x00, 0, 0, 15, 2, 15, 0x2A, 0xFF);
            fdc.Advance(1_000_000);
            Assert.Equal(512, _memory.Count);
            Assert.All(_memory, value => Assert.Equal(0xA5, value));
            Result(fdc, 7);

            _dmaReadCount = 0;
            Command(fdc, 0x45, 0x00, 0, 0, 15, 2, 15, 0x2A, 0xFF);
            fdc.Advance(1_000_000);
            Result(fdc, 7);
            var verify = RawDiskImage.Open(imagePath, FloppyFormats.Ibm1200.Geometry);
            Assert.All(verify.ReadSector(0, 0, 15).Span.ToArray(), value => Assert.Equal(0x5A, value));

            Command(fdc, 0x07, 0x00);
            fdc.Advance(1_000_000);
            Assert.Equal(0, fdc.In(0x3F7));
        }
        finally
        {
            if (File.Exists(imagePath)) File.Delete(imagePath);
            if (File.Exists(imagePath + ".bak")) File.Delete(imagePath + ".bak");
        }
    }

    private static void Command(Fdc765 fdc, params byte[] bytes) { foreach (var value in bytes) fdc.Out(0x3F5, value); }
    private static byte[] Result(Fdc765 fdc, int count) => Enumerable.Range(0, count).Select(_ => fdc.In(0x3F5)).ToArray();
}
