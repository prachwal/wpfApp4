using WpfApp4.Emu.Devices.Pc;

namespace WpfApp4.Emu.Tests.Devices;

public sealed class Cmos146818Tests
{
    [Fact]
    public void Clock_ShouldAdvanceInBcd()
    {
        var cmos = new Cmos146818(cpuClockHz: 32768);
        Write(cmos, 0x00, 0x59);
        Write(cmos, 0x02, 0x34);
        Write(cmos, 0x04, 0x12);
        cmos.Advance(32768);
        Assert.Equal(0x00, Read(cmos, 0x00));
        Assert.Equal(0x35, Read(cmos, 0x02));
    }

    [Fact]
    public void Clock_ShouldAdvanceToNextCentury()
    {
        var cmos = new Cmos146818(cpuClockHz: 32768,
            timeProvider: new FixedClock(new DateTimeOffset(1999, 12, 31, 23, 59, 59, TimeSpan.Zero)));

        cmos.Advance(32768);

        Assert.Equal(0x20, Read(cmos, 0x32));
        Assert.Equal(0, Read(cmos, 0x09));
        Assert.Equal(1, Read(cmos, 0x08));
        Assert.Equal(1, Read(cmos, 0x07));
    }

    [Fact]
    public void Alarm_ShouldRequestIrq8AndReadingCShouldClearFlags()
    {
        var irqCount = 0;
        var cmos = new Cmos146818(() => irqCount++, cpuClockHz: 32768);
        Write(cmos, 0x00, 0x59);
        Write(cmos, 0x01, 0x00);
        Write(cmos, 0x03, 0xC0);
        Write(cmos, 0x05, 0xC0);
        Write(cmos, 0x0B, 0x22);
        cmos.Advance(32768);
        Assert.Equal(1, irqCount);
        Assert.Equal(0xF0, Read(cmos, 0x0C));
        Assert.Equal(0, Read(cmos, 0x0C));
    }

    [Fact]
    public void PeriodicRateSix_ShouldRequestIrqAt1024Hz()
    {
        var irqCount = 0;
        var cmos = new Cmos146818(() => irqCount++, cpuClockHz: 32768);
        Write(cmos, 0x0A, 0x26);
        Write(cmos, 0x0B, 0x40);
        cmos.Advance(32);
        Assert.Equal(1, irqCount);
        Assert.Equal(0xC0, Read(cmos, 0x0C));
    }

    [Fact]
    public void RestoreState_ShouldResumeRtcAndPeriodicPhasesWithPendingIrq()
    {
        var savedIrqs = 0;
        var cmos = new Cmos146818(() => savedIrqs++, cpuClockHz: 32768,
            timeProvider: new FixedClock(new DateTimeOffset(2025, 3, 17, 8, 30, 45, TimeSpan.Zero)));
        Write(cmos, 0x0B, 0x46); // binary, 24-hour mode, periodic IRQ enabled
        Write(cmos, 0x00, 45);
        cmos.Advance(32758);
        var saved = cmos.CaptureState();

        cmos.Advance(10);
        Assert.Equal(1, savedIrqs); // IRQ remains asserted until C is read.
        Assert.Equal(0xD0, Read(cmos, 0x0C));
        Assert.Equal(46, Read(cmos, 0x00));

        var restoredIrqs = 0;
        var restored = new Cmos146818(() => restoredIrqs++, cpuClockHz: 32768,
            timeProvider: new FixedClock(new DateTimeOffset(2025, 3, 17, 8, 30, 45, TimeSpan.Zero)));
        restored.RestoreState(saved);
        restored.Advance(10);

        Assert.Equal(0, restoredIrqs);
        Assert.Equal(0xD0, Read(restored, 0x0C));
        Assert.Equal(46, Read(restored, 0x00));
        restored.Advance(32);
        Assert.Equal(1, restoredIrqs);
    }

    [Fact]
    public void ResetAndSet_ShouldClearOnlyDocumentedControlBits()
    {
        var clears = 0;
        var cmos = new Cmos146818(cpuClockHz: 32768, clearIrq8: () => clears++);
        Write(cmos, 0x00, 0x45);
        Write(cmos, 0x0E, 0xA5);
        Write(cmos, 0x0B, 0x7F);
        cmos.Advance(32);
        Write(cmos, 0x0B, 0xFF);
        Assert.Equal(0xEF, Read(cmos, 0x0B)); // SET clears UIE.
        cmos.Advance(32768);
        Assert.Equal(0x45, Read(cmos, 0x00));
        cmos.Reset();
        Assert.Equal(1, clears);
        Assert.Equal(0x87, Read(cmos, 0x0B));
        Assert.Equal(0, Read(cmos, 0x0C));
        Assert.Equal(0xA5, Read(cmos, 0x0E));
        Assert.Equal(0x45, Read(cmos, 0x00));
    }

    [Fact]
    public void EnablingPeriodicInterruptWithPendingFlag_ShouldAssertUntilRegisterCIsRead()
    {
        var requests = 0;
        var clears = 0;
        var cmos = new Cmos146818(() => requests++, cpuClockHz: 32768, clearIrq8: () => clears++);
        cmos.Advance(32);
        Assert.Equal(0, requests);
        Write(cmos, 0x0B, 0x42);
        cmos.Advance(64);
        Assert.Equal(1, requests);
        Assert.Equal(0xC0, Read(cmos, 0x0C));
        Assert.Equal(1, clears);
        cmos.Advance(32);
        Assert.Equal(2, requests);
    }

    [Theory]
    [InlineData(0x66)]
    [InlineData(0x76)]
    public void DividerReset_ShouldStopEventsAndRestartWithHalfSecondToFirstUpdate(byte reset)
    {
        var requests = 0;
        var cmos = new Cmos146818(() => requests++, cpuClockHz: 32768);
        Write(cmos, 0x00, 0x45);
        Write(cmos, 0x0B, 0x50);
        Write(cmos, 0x0A, reset);
        cmos.Advance(65536);
        Assert.Equal(0x45, Read(cmos, 0x00));
        Assert.Equal(0, Read(cmos, 0x0C));
        Assert.Equal(0, requests);
        Assert.Equal(0, Read(cmos, 0x0A) & 0x80);
        Write(cmos, 0x0A, 0x26);
        cmos.Advance(16383);
        Assert.Equal(0x45, Read(cmos, 0x00));
        cmos.Advance(1);
        Assert.Equal(0x46, Read(cmos, 0x00));
        Assert.Equal(1, requests);
    }

    [Fact]
    public void RestoreState_ShouldRestoreEveryCmosByteAndIndexWithoutPersistence()
    {
        var cmos = new Cmos146818(cpuClockHz: 32768);
        byte[] allBytes = [.. Enumerable.Range(0, 64).Select(static value => (byte)(value * 3))];
        var saved = new Cmos146818State(1, allBytes, 0x8F, 123, 456);

        cmos.RestoreState(saved);

        var restored = cmos.CaptureState();
        Assert.Equal(allBytes, restored.Ram);
        Assert.Equal(0x8F, restored.Index);
        Assert.True(cmos.NmiMasked);
        Assert.Equal(123, restored.SubsecondCycles);
        Assert.Equal(456, restored.PeriodicCycles);
    }

    [Fact]
    public void RestoreState_ShouldNotWriteOrRollbackPersistentCmosUntilNextGuestWrite()
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        string file = Path.Combine(directory, "cmos-test.bin");
        try
        {
            var cmos = new Cmos146818(cpuClockHz: 32768, profile: "test", storageDirectory: directory);
            Write(cmos, 0x10, 0x22);
            var saved = cmos.CaptureState();
            Write(cmos, 0x11, 0x66);

            cmos.RestoreState(saved);

            Assert.Equal(0x22, Read(cmos, 0x10));
            Assert.Equal(0x66, File.ReadAllBytes(file)[0x11]);
            Write(cmos, 0x11, 0x44);
            byte[] persisted = File.ReadAllBytes(file);
            Assert.Equal(0x22, persisted[0x10]);
            Assert.Equal(0x44, persisted[0x11]);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void RestoreState_ShouldRejectMalformedStateBeforeChangingCmos()
    {
        var cmos = new Cmos146818(cpuClockHz: 32768);
        Write(cmos, 0x0E, 0xA5);
        var before = cmos.CaptureState();
        var malformed = before with { Ram = new byte[63] };

        Assert.Throws<InvalidDataException>(() => cmos.RestoreState(malformed));

        var after = cmos.CaptureState();
        Assert.Equal(before.Ram, after.Ram);
        Assert.Equal(before.Index, after.Index);
        Assert.Equal(before.SubsecondCycles, after.SubsecondCycles);
        Assert.Equal(before.PeriodicCycles, after.PeriodicCycles);
    }

    [Fact]
    public void ConfigurationWrites_ShouldUpdateChecksumAndPersist()
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var cmos = new Cmos146818(profile: "test", storageDirectory: directory,
                timeProvider: new FixedClock(new DateTimeOffset(2025, 3, 17, 8, 30, 45, TimeSpan.Zero)));
            Write(cmos, 0x10, 0x22);
            var checksum = (Read(cmos, 0x2E) << 8) | Read(cmos, 0x2F);
            Assert.Equal(0x22 + 0x20 + 0x41 + 0x80 + 0x02 + 0x04, checksum);
            var reloaded = new Cmos146818(profile: "test", storageDirectory: directory,
                timeProvider: new FixedClock(new DateTimeOffset(2026, 8, 24, 20, 15, 5, TimeSpan.Zero)));
            Assert.Equal(0x22, Read(reloaded, 0x10));
            Assert.Equal(0x20, Read(reloaded, 0x04));
            Assert.Equal(0x05, Read(reloaded, 0x00));
            Assert.Equal(0x26, Read(reloaded, 0x09));
            AssertChecksum(reloaded);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    // Świeży CMOS płyty AT: zasilanie podtrzymane (0Dh bit 7), bajt diagnostyczny czysty (0Eh = 0) i poprawna suma 2Eh/2Fh.
    [Fact]
    public void FreshAtCmos_ShouldReportValidPowerAndCleanDiagnosticByte()
    {
        var cmos = new Cmos146818(cpuClockHz: 6_000_000, installedRamBytes: 2 * 1024 * 1024);
        Assert.Equal(0x80, Read(cmos, 0x0D) & 0x80);
        Assert.Equal(0, Read(cmos, 0x0E));
        var sum = 0;
        for (var i = 0x10; i <= 0x2D; i++) sum += Read(cmos, (byte)i);
        Assert.Equal(sum, (Read(cmos, 0x2E) << 8) | Read(cmos, 0x2F));
    }

    // UIP trwa ok. 244 µs (około 1464 cykli przy 6 MHz) na każdą sekundę; BIOS AT czeka na jego zejście, zanim odczyta czas.
    [Fact]
    public void UpdateInProgress_ShouldLastAboutTwoHundredFortyFourMicrosecondsPerSecond()
    {
        var cmos = new Cmos146818(cpuClockHz: 6_000_000, installedRamBytes: 2 * 1024 * 1024);
        var uipCycles = 0;
        for (var cycle = 0; cycle < 6_000_000; cycle += 100)
        {
            cmos.Advance(100);
            if ((Read(cmos, 0x0A) & 0x80) != 0) uipCycles += 100;
        }
        Assert.InRange(uipCycles, 1_200, 1_700);
    }

    // Pamięć ponad 16 MiB raportują 34h–35h w blokach 64 KiB; wartości starszych pól pozostają ograniczone do 15 MiB.
    [Theory]
    [InlineData(512, 0x0200, 0, 0)]
    [InlineData(640, 0x0280, 0, 0)]
    [InlineData(1024, 0x0280, 0, 0)]
    [InlineData(2048, 0x0280, 1024, 0)]
    [InlineData(16384, 0x0280, 15360, 0)]
    [InlineData(32768, 0x0280, 15360, 256)]
    [InlineData(65536, 0x0280, 15360, 768)]
    public void SetMemorySize_ShouldWriteBaseExtendedAndAbove16MiBWithChecksum(int ramKb, int baseKb, int extendedKb, int above16MiBBlocks)
    {
        var cmos = new Cmos146818(cpuClockHz: 6_000_000, installedRamBytes: 2 * 1024 * 1024);

        cmos.SetMemorySize(ramKb * 1024);

        Assert.Equal(baseKb, ReadWord(cmos, 0x15));
        Assert.Equal(extendedKb, ReadWord(cmos, 0x17));
        Assert.Equal(extendedKb, ReadWord(cmos, 0x30));
        Assert.Equal(above16MiBBlocks, ReadWord(cmos, 0x34));
        AssertChecksum(cmos);
    }

    // Plik CMOS jest utrwalany: wartości z poprzedniego startu (2048 KB) muszą ustąpić po SetMemorySize(640 KB).
    [Fact]
    public void SetMemorySize_ShouldOverrideMemorySizePersistedByEarlierStart()
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var first = new Cmos146818(profile: "test", storageDirectory: directory, installedRamBytes: 2 * 1024 * 1024);
            Write(first, 0x10, 0x22);
            Assert.Equal(1024, ReadWord(first, 0x17));

            var reopened = new Cmos146818(profile: "test", storageDirectory: directory, installedRamBytes: 2 * 1024 * 1024);
            reopened.SetMemorySize(640 * 1024);

            Assert.Equal(0x0280, ReadWord(reopened, 0x15));
            Assert.Equal(0, ReadWord(reopened, 0x17));
            Assert.Equal(0, ReadWord(reopened, 0x30));
            AssertChecksum(reopened);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    private static int ReadWord(Cmos146818 cmos, byte low) => (Read(cmos, (byte)(low + 1)) << 8) | Read(cmos, low);

    private static void AssertChecksum(Cmos146818 cmos)
    {
        var sum = 0;
        for (var i = 0x10; i <= 0x2D; i++) sum += Read(cmos, (byte)i);
        Assert.Equal(sum, (Read(cmos, 0x2E) << 8) | Read(cmos, 0x2F));
    }

    private static void Write(Cmos146818 cmos, byte index, byte value) { cmos.Out(0x70, index); cmos.Out(0x71, value); }
    private static byte Read(Cmos146818 cmos, byte index) { cmos.Out(0x70, index); return cmos.In(0x71); }

    private sealed class FixedClock(DateTimeOffset timestamp) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => timestamp;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
