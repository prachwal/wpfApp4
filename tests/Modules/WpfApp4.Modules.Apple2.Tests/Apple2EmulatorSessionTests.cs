using System.IO;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using WpfApp4.Emu.Machines.Apple2;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Modules.Apple2.Services;
using WpfApp4.RasterDisplay.Glyphs;
using Xunit.Abstractions;

namespace WpfApp4.Modules.Apple2.Tests;

public sealed class Apple2EmulatorSessionTests(ITestOutputHelper output)
{
    private static readonly byte[] PrinterTestBytes = [0x41, 0x0D, 0x0A, 0x0C];
    private const uint LoresMagenta = 0xFFDD0033;
    private const uint LoresDarkBlue = 0xFF000099;
    private const uint LoresPurple = 0xFFDD22DD;
    private const uint LoresMediumBlue = 0xFF2222FF;
    private const uint HiResBlack = 0xFF000000;
    private const uint HiResWhite = 0xFFFFFFFF;
    private const uint HiResViolet = 0xFFD660EF;
    private const uint HiResGreen = 0xFF68E043;
    private const uint HiResBlue = 0xFF4BB8F1;
    private const uint HiResOrange = 0xFFE6792E;

    [Fact]
    public void NtscFrameRenderAllocatesNoMemory()
    {
        using Apple2EmulatorSession session = new();
        byte[] screen = new byte[8192];
        for (int i = 0; i < screen.Length; i++) screen[i] = (byte)((i * 73 + 0x55) & 255);
        session.WriteMemory(0x2000, screen);
        session.WriteMemory(0xC050, [0]);
        session.WriteMemory(0xC057, [0]);
        session.StepFrame();
        session.StepFrame();
        uint[] frame = new uint[session.FrameWidth * session.FrameHeight];
        long version = -1;
        Assert.True(session.TryRender(ref version, frame));
        long best = long.MaxValue;
        for (int pass = 0; pass < 5; pass++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < 10; i++)
            {
                version = -1;
                session.TryRender(ref version, frame);
            }
            long elapsed = Stopwatch.GetTimestamp() - start;
            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - allocated);
            best = Math.Min(best, elapsed);
        }
        output.WriteLine($"NTSC HGR best-of-five: {Stopwatch.GetElapsedTime(0, best).TotalMilliseconds:F3} ms / 10 frames, 0 B allocated.");
    }

    [Fact]
    public void CompletedHiResFrameUsesNtscCarrierPhase()
    {
        using Apple2EmulatorSession session = new();
        session.WriteMemory(0x2000, [0x81]);
        session.WriteMemory(0xC050, [0]);
        session.WriteMemory(0xC057, [0]);
        session.StepFrame();
        session.StepFrame();
        uint[] frame = new uint[session.FrameWidth * session.FrameHeight];
        long version = -1;
        Assert.True(session.TryRender(ref version, frame));
        uint pixel = frame[0];
        Assert.True((pixel & 255) > ((pixel >> 8) & 255));
        Assert.True(((pixel >> 8) & 255) > ((pixel >> 16) & 255));
        Assert.Equal(HiResBlack, frame[20]);
    }

    [Fact]
    public void MixedSwitchWithinScanlineRendersTextOnlyInItsColumns()
    {
        using Apple2EmulatorSession session = new();
        FieldInfo field = typeof(Apple2EmulatorSession).GetField("_machine", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Apple2Machine machine = (Apple2Machine)field.GetValue(session)!;
        long cycle = 0;
        machine.Bus.SetCycleSource(() => cycle);
        session.WriteMemory(0x0400 + 0x250 + 11, [0xA0]);
        session.WriteMemory(0xC050, [0]); session.WriteMemory(0xC057, [0]);
        cycle = 65 * 160 + 35; session.WriteMemory(0xC053, [0]);
        cycle = 65 * 160 + 45; session.WriteMemory(0xC052, [0]);
        cycle = 65 * 262 - 1;
        uint[] frame = new uint[session.FrameWidth * session.FrameHeight];
        long version = -1;
        Assert.True(session.TryRender(ref version, frame));
        Assert.Equal(HiResBlack, frame[160 * session.FrameWidth + 10 * 7]);
        Assert.Equal(0xFF17191Cu, frame[160 * session.FrameWidth + 11 * 7]);
        Assert.Equal(HiResBlack, frame[160 * session.FrameWidth + 21 * 7]);
    }

    [Fact]
    public void DiagnosticFirmwareStartsAndTypesAKey()
    {
        Apple2EmulatorSession session = new();
        Assert.False(session.StepFrame());
        Assert.Contains("APPLE II READY 48K", session.ReadScreenText(), StringComparison.Ordinal);
        Assert.Equal(' ', session.ReadScreenText()[19]);

        Assert.True(session.TypeText("a"));
        Assert.False(session.StepFrame());
        Assert.Equal('A', session.ReadScreenText()[41]);
    }

    [Fact]
    public void ParallelPrinterCapturesStrobedBytesIncludingCrLfAndFormFeed()
    {
        using Apple2EmulatorSession session = new();
        Assert.Null(session.PrinterStatus);

        Assert.True(session.SetPrinter("fx80"));
        Assert.NotNull(session.PrinterCardForTests);
        foreach (byte value in PrinterTestBytes)
        {
            session.WriteMemory(0xC090, [value]);
            session.WriteMemory(0xC092, [0]);
        }

        Assert.Equal(PrinterTestBytes, session.RawPrintout());
        Assert.Equal(PrinterTestBytes.Length, session.PrinterStatus?.BytesReceived);
        Assert.True(session.SetPrinter(null));
        Assert.Null(session.PrinterCardForTests);
    }

    [Fact]
    public void SuperSerialCardAttachesInSlotTwoAndExposes6551Registers()
    {
        using Apple2EmulatorSession session = new();
        Assert.False(session.HasSuperSerialCard);

        Assert.True(session.SetSuperSerialCard(true));
        session.WriteMemory(0xC0AB, [0x0E]);
        session.WriteMemory(0xC0AA, [0x01]);
        Assert.Equal((byte)0x0E, session.SuperSerialCardForTests!.Acia.Control);
        Assert.True(session.HasSuperSerialCard);
        Assert.True(session.SetSuperSerialCard(false));
        Assert.False(session.HasSuperSerialCard);
    }

    [Fact]
    public void SuperSerialCardAttachmentFailsWhenSlotTwoIsOccupied()
    {
        using Apple2EmulatorSession session = new();
        FieldInfo machineField = typeof(Apple2EmulatorSession).GetField("_machine", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Apple2Machine machine = (Apple2Machine)machineField.GetValue(session)!;
        machine.Bus.Expansions.Insert(2, new Apple2SuperSerialCard(new SerialHostEndpoint()));

        Assert.Throws<InvalidOperationException>(() => session.SetSuperSerialCard(true));
        Assert.False(session.HasSuperSerialCard);
    }

    [Fact]
    public void CharacterRomBuildsInverseAndNormalGlyphs()
    {
        byte[] rom = new byte[2048];
        rom[0x3E * 8 + 1] = 0x10;
        RasterGlyphFont font = Apple2CharacterFont.Create(rom);

        Assert.Equal(7, font.GlyphWidth);
        Assert.Equal(8, font.GlyphHeight);
        Assert.Equal(0xFE, font.GetGlyphRows(0)[0]);
        Assert.Equal(0x00, font.GetGlyphRows(0x80)[0]);
        Assert.Equal(0x20, font.GetGlyphRows(0xBE)[1]);
    }

    [Fact]
    public void FallbackFontUsesAppleTwoCharacterGeometryAndEncoding()
    {
        RasterGlyphFont font = Apple2CharacterFont.CreateFallback();

        Assert.Equal(7, font.GlyphWidth);
        Assert.Equal(8, font.GlyphHeight);
        ReadOnlySpan<byte> inverseA = font.GetGlyphRows(0x41);
        ReadOnlySpan<byte> normalA = font.GetGlyphRows(0xC1);
        for (int row = 0; row < 8; row++) Assert.Equal((byte)(inverseA[row] ^ 0xFE), normalA[row]);
    }

    [Fact]
    public void SessionRendersTheFixedAppleTwoFrameSize()
    {
        using Apple2EmulatorSession session = new();
        uint[] frame = new uint[session.FrameWidth * session.FrameHeight];
        long version = -1;

        Assert.Equal(280, session.FrameWidth);
        Assert.Equal(192, session.FrameHeight);
        Assert.True(session.TryRender(ref version, frame));
    }

    [Fact]
    public void LoresMapsLowAndHighNibblesToTopAndBottomHalfRows()
    {
        using Apple2EmulatorSession session = new();
        session.WriteMemory(0xC050, [0]);
        session.WriteMemory(0xC056, [0]);
        session.WriteMemory(0x0400, [0x21]);
        uint[] frame = new uint[session.FrameWidth * session.FrameHeight];
        long version = -1;

        Assert.True(session.TryRender(ref version, frame));
        Assert.Equal(LoresMagenta, frame[0]);
        Assert.Equal(LoresMagenta, frame[3 * session.FrameWidth + 6]);
        Assert.Equal(LoresDarkBlue, frame[4 * session.FrameWidth]);
        Assert.Equal(LoresDarkBlue, frame[7 * session.FrameWidth + 6]);
    }

    [Fact]
    public void LoresUsesInterleavedRowsAndPageTwoSoftSwitch()
    {
        using Apple2EmulatorSession session = new();
        session.WriteMemory(0xC050, [0]);
        session.WriteMemory(0xC056, [0]);
        session.WriteMemory(0x0480, [0x43]);
        session.WriteMemory(0x0800, [0x76]);
        session.WriteMemory(0xC055, [0]);
        uint[] frame = new uint[session.FrameWidth * session.FrameHeight];
        long version = -1;

        Assert.True(session.TryRender(ref version, frame));
        Assert.Equal(LoresMediumBlue, frame[0]);
        Assert.Equal(0xFF66AAFFu, frame[4 * session.FrameWidth]);

        session.WriteMemory(0xC054, [0]);
        version = -1;
        Assert.True(session.TryRender(ref version, frame));
        Assert.Equal(LoresPurple, frame[8 * session.FrameWidth]);
        Assert.Equal(0xFF007722u, frame[12 * session.FrameWidth]);
    }

    [Fact]
    public void HiResMapsInterleavedRowsAndSevenBitsToPixels()
    {
        using Apple2EmulatorSession session = new();
        session.WriteMemory(0xC050, [0]);
        session.WriteMemory(0xC057, [0]);
        session.WriteMemory(0xC054, [0]);
        session.WriteMemory(0x2002, [0b0100_1001]);
        session.WriteMemory(0x3C01, [0b0000_0010]);
        session.WriteMemory(0x2082, [0b0000_0100]);
        session.WriteMemory(0x3FA7, [0b0100_0000]);
        session.WriteMemory(0x2028, [0b0000_0001]);
        session.WriteMemory(0x3FF7, [0b0000_0001]);
        uint[] frame = new uint[session.FrameWidth * session.FrameHeight];
        long version = -1;

        Assert.True(session.TryRender(ref version, frame));
        Assert.Equal(HiResViolet, frame[14]);
        Assert.Equal(HiResBlack, frame[15]);
        Assert.Equal(HiResGreen, frame[17]);
        Assert.Equal(HiResViolet, frame[20]);
        Assert.Equal(HiResViolet, frame[7 * session.FrameWidth + 8]);
        Assert.Equal(HiResViolet, frame[8 * session.FrameWidth + 16]);
        Assert.Equal(HiResGreen, frame[63 * session.FrameWidth + 279]);
        Assert.Equal(HiResViolet, frame[64 * session.FrameWidth]);
        Assert.Equal(HiResGreen, frame[191 * session.FrameWidth + 273]);
    }

    [Fact]
    public void HiResSelectsPageTwoAndUsesHighBitForColorPhase()
    {
        using Apple2EmulatorSession session = new();
        session.WriteMemory(0xC050, [0]);
        session.WriteMemory(0xC057, [0]);
        session.WriteMemory(0xC054, [0]);
        session.WriteMemory(0x2000, [0b0000_0001]);
        session.WriteMemory(0x4000, [0b1100_0000]);
        session.WriteMemory(0xC055, [0]);
        uint[] frame = new uint[session.FrameWidth * session.FrameHeight];
        long version = -1;

        Assert.True(session.TryRender(ref version, frame));
        Assert.Equal(HiResBlack, frame[0]);
        Assert.Equal(HiResBlue, frame[6]);

        session.WriteMemory(0xC054, [0]);
        version = -1;
        Assert.True(session.TryRender(ref version, frame));
        Assert.Equal(HiResViolet, frame[0]);
        Assert.Equal(HiResBlack, frame[6]);
    }

    [Fact]
    public void HiResArtifactColorsUseBitPhaseAndD7PaletteDelay()
    {
        using Apple2EmulatorSession session = new();
        session.WriteMemory(0xC050, [0]);
        session.WriteMemory(0xC057, [0]);
        session.WriteMemory(0x2000, [0b0000_0101]);
        session.WriteMemory(0x2001, [0b1000_0001]);
        session.WriteMemory(0x2002, [0b1000_0001]);
        uint[] frame = new uint[session.FrameWidth * session.FrameHeight];
        long version = -1;

        Assert.True(session.TryRender(ref version, frame));
        Assert.Equal(HiResViolet, frame[0]);
        Assert.Equal(HiResBlack, frame[1]);
        Assert.Equal(HiResViolet, frame[2]);
        Assert.Equal(HiResOrange, frame[7]);
        Assert.Equal(HiResBlack, frame[8]);
        Assert.Equal(HiResBlue, frame[14]);
    }

    [Fact]
    public void HiResAdjacentLitPixelsAcrossByteBoundaryRenderWhite()
    {
        using Apple2EmulatorSession session = new();
        session.WriteMemory(0xC050, [0]);
        session.WriteMemory(0xC057, [0]);
        session.WriteMemory(0x2000, [0b0100_0000]);
        session.WriteMemory(0x2001, [0b0000_0001]);
        uint[] frame = new uint[session.FrameWidth * session.FrameHeight];
        long version = -1;

        Assert.True(session.TryRender(ref version, frame));
        Assert.Equal(HiResWhite, frame[6]);
        Assert.Equal(HiResWhite, frame[7]);
    }

    [Fact]
    public void HiResSolidAndAlternatingRunsHaveExpectedArtifactColors()
    {
        using Apple2EmulatorSession session = new();
        session.WriteMemory(0xC050, [0]);
        session.WriteMemory(0xC057, [0]);
        session.WriteMemory(0x2000, [0b0001_1111]);
        session.WriteMemory(0x2001, [0b0101_0101]);
        session.WriteMemory(0x2002, [0b0010_1010]);
        uint[] frame = new uint[session.FrameWidth * session.FrameHeight];
        long version = -1;

        Assert.True(session.TryRender(ref version, frame));
        for (int x = 0; x < 5; x++) Assert.Equal(HiResWhite, frame[x]);
        Assert.Equal(HiResBlack, frame[5]);
        Assert.Equal(HiResGreen, frame[7]);
        Assert.Equal(HiResBlack, frame[8]);
        Assert.Equal(HiResGreen, frame[9]);
        Assert.Equal(HiResGreen, frame[15]);
        Assert.Equal(HiResBlack, frame[16]);
        Assert.Equal(HiResGreen, frame[17]);
    }

    [Fact]
    public void MixedModeKeepsGraphicsAboveLine160AndShowsSelectedTextPageBelow()
    {
        using Apple2EmulatorSession mixed = new();
        mixed.WriteMemory(0x0800, [0x21]);
        mixed.WriteMemory(0x09D0, [0x31]);
        mixed.WriteMemory(0x0A50, [0xC1]);
        mixed.WriteMemory(0xC050, [0]);
        mixed.WriteMemory(0xC056, [0]);
        mixed.WriteMemory(0xC053, [0]);
        mixed.WriteMemory(0xC055, [0]);
        uint[] mixedFrame = new uint[mixed.FrameWidth * mixed.FrameHeight];
        long mixedVersion = -1;

        Assert.True(mixed.TryRender(ref mixedVersion, mixedFrame));
        Assert.Equal(LoresMagenta, mixedFrame[0]);
        Assert.Equal(LoresPurple, mixedFrame[159 * mixed.FrameWidth]);

        using Apple2EmulatorSession text = new();
        text.WriteMemory(0x0800, [0xC1]);
        text.WriteMemory(0xC055, [0]);
        uint[] textFrame = new uint[text.FrameWidth * text.FrameHeight];
        long textVersion = -1;
        Assert.True(text.TryRender(ref textVersion, textFrame));

        Assert.True(mixedFrame.AsSpan(160 * mixed.FrameWidth, 8 * mixed.FrameWidth)
            .SequenceEqual(textFrame.AsSpan(0, 8 * text.FrameWidth)));
    }

    [Fact]
    public void MixedModeHiResKeepsTextBelowLine160()
    {
        using Apple2EmulatorSession mixed = new();
        mixed.WriteMemory(0x4000, [0x01]);
        mixed.WriteMemory(0x5DD0, [0x01]);
        mixed.WriteMemory(0x0A50, [0xC1]);
        mixed.WriteMemory(0xC050, [0]);
        mixed.WriteMemory(0xC057, [0]);
        mixed.WriteMemory(0xC053, [0]);
        mixed.WriteMemory(0xC055, [0]);
        uint[] mixedFrame = new uint[mixed.FrameWidth * mixed.FrameHeight];
        long mixedVersion = -1;

        Assert.True(mixed.TryRender(ref mixedVersion, mixedFrame));
        Assert.Equal(HiResViolet, mixedFrame[0]);
        Assert.Equal(HiResViolet, mixedFrame[159 * mixed.FrameWidth]);

        using Apple2EmulatorSession text = new();
        text.WriteMemory(0x0800, [0xC1]);
        text.WriteMemory(0xC055, [0]);
        uint[] textFrame = new uint[text.FrameWidth * text.FrameHeight];
        long textVersion = -1;
        Assert.True(text.TryRender(ref textVersion, textFrame));

        Assert.True(mixedFrame.AsSpan(160 * mixed.FrameWidth, 8 * mixed.FrameWidth)
            .SequenceEqual(textFrame.AsSpan(0, 8 * text.FrameWidth)));
    }

    [Fact]
    public void ReadScreenTextUsesVisibleTextPageAndMixedRows()
    {
        using Apple2EmulatorSession session = new();
        session.WriteMemory(0x0400, [0xC1]);
        session.WriteMemory(0x0800, [0xC2]);
        session.WriteMemory(0x0A50, [0xC3]);
        session.WriteMemory(0xC055, [0]);

        Assert.Equal('B', session.ReadScreenText()[0]);

        session.WriteMemory(0xC050, [0]);
        session.WriteMemory(0xC053, [0]);
        string[] mixedRows = session.ReadScreenText().Split('\n');

        Assert.Equal(new string(' ', Apple2EmulatorSession.Columns), mixedRows[0]);
        Assert.Equal('C', mixedRows[20][0]);
    }

    [Fact]
    public void TypeTextAcceptsControlBForIntegerBasic()
    {
        Apple2EmulatorSession session = new();

        Assert.True(session.TypeText("\u0002\r"));
    }

    [Fact]
    public void SaveStatePreservesLanguageCardRam()
    {
        Apple2EmulatorSession session = new();
        Assert.True(session.SetLanguageCard(true));
        session.WriteMemory(0xC083, [0]);
        session.WriteMemory(0xC083, [0]);
        session.WriteMemory(0xD000, [0x57]);
        byte[] state = session.SaveState();
        session.WriteMemory(0xD000, [0x22]);

        session.LoadState(state);

        Assert.Equal(0x57, session.ReadMemory(0xD000, 1)[0]);
    }

    [Fact]
    public void SaveStateRestoresDiskTwoDriveMedia()
    {
        string path = Path.Combine(Path.GetTempPath(), $"apple2-{Guid.NewGuid():N}.do");
        string path2 = Path.Combine(Path.GetTempPath(), $"apple2-{Guid.NewGuid():N}.po");
        File.WriteAllBytes(path, new byte[Apple2Disk2Card.ImageSize]);
        File.WriteAllBytes(path2, new byte[Apple2Disk2Card.ImageSize]);
        byte[] state;
        using (Apple2EmulatorSession session = new())
        {
            InstallDiskTwoCard(session);
            session.InsertDisk(path, writable: false);
            session.InsertDisk(path2, driveIndex: 1, writable: false);
            state = session.SaveState();
        }

        try
        {
            using Apple2EmulatorSession restored = new();
            InstallDiskTwoCard(restored);
            restored.LoadState(state);

            Assert.Equal(Path.GetFullPath(path), restored.DiskDrives[0].Path);
            Assert.False(restored.DiskDrives[0].Writable);
            Assert.Equal(Path.GetFullPath(path2), restored.DiskDrives[1].Path);
            Assert.False(restored.DiskDrives[1].Writable);
        }
        finally
        {
            File.Delete(path);
            File.Delete(path2);
        }
    }

    [Fact]
    public void ThirteenSectorD13MediaMatchesOnlyTheThirteenSectorCard()
    {
        string path = Path.Combine(Path.GetTempPath(), $"apple2-{Guid.NewGuid():N}.d13");
        string wrongFormatPath = Path.Combine(Path.GetTempPath(), $"apple2-{Guid.NewGuid():N}.do");
        File.WriteAllBytes(path, new byte[Apple2Disk2Codec13.ImageSize]);
        File.WriteAllBytes(wrongFormatPath, new byte[Apple2Disk2Card.ImageSize]);
        try
        {
            byte[] state;
            using (Apple2EmulatorSession session = new())
            {
                Apple2Disk2Card card = InstallDiskTwoCard(session, 13);
                Assert.Throws<InvalidOperationException>(() => session.InsertDisk(wrongFormatPath, writable: false));
                session.InsertDisk(path, writable: false);
                Assert.Equal(Apple2Disk2Codec13.TrackByteCount, card.CopyTrack(0, 0)!.Length);
                state = session.SaveState();
            }

            using Apple2EmulatorSession restored = new();
            InstallDiskTwoCard(restored, 13);
            restored.LoadState(state);
            Assert.Equal(Path.GetFullPath(path), restored.DiskDrives[0].Path);
            Assert.False(restored.DiskDrives[0].Writable);
        }
        finally
        {
            File.Delete(path);
            File.Delete(wrongFormatPath);
        }
    }

    [Fact]
    public void MalformedDiskStateDoesNotWriteBackDirtyHostMedia()
    {
        string path = Path.Combine(Path.GetTempPath(), $"apple2-{Guid.NewGuid():N}.do");
        byte[] original = new byte[Apple2Disk2Card.ImageSize];
        File.WriteAllBytes(path, original);
        try
        {
            using Apple2EmulatorSession session = new();
            Apple2Disk2Card card = InstallDiskTwoCard(session);
            session.InsertDisk(path);
            card.ReadIo(0x09);
            card.ReadIo(0x0F);
            card.WriteIo(0x0D, 0xD5);
            card.ReadIo(0x0C);
            card.Advance(4);
            Assert.True(session.DiskDrives[0].UnsavedChanges);

            Apple2SaveState saved = JsonSerializer.Deserialize<Apple2SaveState>(session.SaveState())!;
            Apple2Disk2CardState badCard = saved.Bus.Disk2! with { HeadPhase0 = Apple2Disk2Card.TrackCount * 2 };
            byte[] malformed = JsonSerializer.SerializeToUtf8Bytes(saved with
            {
                Bus = saved.Bus with { Disk2 = badCard }
            });

            Assert.Throws<InvalidDataException>(() => session.LoadState(malformed));
            Assert.True(session.DiskDrives[0].UnsavedChanges);
            Assert.Equal(original, File.ReadAllBytes(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static Apple2Disk2Card InstallDiskTwoCard(Apple2EmulatorSession session, int sectorsPerTrack = Apple2Disk2Card.SectorCount)
    {
        FieldInfo machineField = typeof(Apple2EmulatorSession).GetField("_machine", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Apple2Machine machine = (Apple2Machine)machineField.GetValue(session)!;
        Apple2Disk2Card card = new(new byte[Apple2Disk2Card.PromSize], new byte[Apple2Disk2Card.PromSize], sectorsPerTrack);
        machine.Bus.Expansions.Insert(6, card);
        return card;
    }

    [Fact]
    public void SlotCardSelectionEnforcesCompatibilityAndExcludesUsedCardsAcrossSlots()
    {
        using Apple2EmulatorSession session = new();

        Assert.True(session.SetSlotCard(0, Apple2Expansions.Saturn128kId));
        Assert.Equal(Apple2Expansions.Saturn128kId, session.GetSlotCardId(0));
        Assert.False(session.SetSlotCard(0, Apple2Expansions.MockingboardId));
        Assert.False(session.SetSlotCard(1, Apple2Expansions.LanguageCardId));

        Assert.True(session.SetSlotCard(4, Apple2Expansions.MockingboardId));
        Assert.Equal(Apple2Expansions.MockingboardId, session.GetSlotCardId(4));
        Assert.False(session.SetSlotCard(5, Apple2Expansions.MockingboardId));

        Assert.True(session.SetSlotCard(4, null));
        Assert.Null(session.GetSlotCardId(4));
        Assert.True(session.SetSlotCard(5, Apple2Expansions.MockingboardId));
        Assert.Equal(Apple2Expansions.MockingboardId, session.GetSlotCardId(5));
    }
}
