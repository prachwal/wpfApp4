using System.Diagnostics;
using WpfApp4.Emu.Machines.Apple2;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.Apple2.Tests;

public sealed class Apple2VideoScannerTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(0, 0x207F)]
    [InlineData(8, 0x20FF)]
    [InlineData(64, 0x2027)]
    [InlineData(128, 0x204F)]
    [InlineData(191, 0x3FCF)]
    public void HiResPreviousByteUsesBlankingAddress(int line, int address)
    {
        Assert.Equal(address, Apple2NtscSignal.HiResPreviousByteAddress(line, 0x2000));
        Assert.Equal(address + 0x2000, Apple2NtscSignal.HiResPreviousByteAddress(line, 0x4000));
    }

    [Fact]
    public void NtscLeftHalfDotRequiresBothPreviousBitAndDelay()
    {
        byte[] bytes = new byte[40];
        uint[] pixels = new uint[Apple2NtscSignal.PixelsPerLine];
        uint[] palette = [0xFFFF0000, 0xFF00FF00, 0xFF0000FF, 0xFFFFFF00];
        Apple2NtscSignal.DecodeHiResLine(bytes, pixels, palette, previousByteBit6: true);
        Assert.Equal(0xFF000000u, pixels[0]);
        bytes[0] = 0x80;
        Apple2NtscSignal.DecodeHiResLine(bytes, pixels, palette);
        Assert.Equal(0xFF000000u, pixels[0]);
        Apple2NtscSignal.DecodeHiResLine(bytes, pixels, palette, previousByteBit6: true);
        Assert.NotEqual(0xFF000000u, pixels[0]);
    }

    [Fact]
    public void ScannerLatchesPreviousByteBeforeVisibleLineAcrossSnapshot()
    {
        long cycle = 0;
        Apple2Bus bus = new(new byte[Apple2Bus.RomLength]);
        bus.SetCycleSource(() => cycle);
        bus.Write(0x207F, 0x40);
        bus.Write(0x2000, 0x80);
        bus.Write(0xC050, 0); bus.Write(0xC057, 0);
        cycle = 24;
        bus.Write(0x207F, 0); // Synchronizes the preceding byte before changing it.
        Apple2BusState snapshot = bus.CaptureState();
        cycle = 65 * 262 - 1;
        byte[] frame = new byte[192 * 40], mask = new byte[192 * 40], previous = new byte[192];
        Assert.True(bus.TryCopyScannedHiRes(frame, mask, previous));
        Assert.Equal(0x40, previous[0]);
        bus.RestoreState(snapshot);
        Assert.True(bus.TryCopyScannedHiRes(frame, mask, previous));
        Assert.Equal(0x40, previous[0]);
    }

    [Fact]
    public void NtscDecoderFiltersChromaAcrossAColorTransition()
    {
        byte[] bytes = new byte[40];
        for (int i = 0; i < bytes.Length; i++)
            bytes[i] = (byte)(((i & 1) == 0) == (i < 20) ? 0x55 : 0x2A);
        uint[] palette = [0xFFFF0000, 0xFF00FF00, 0xFF0000FF, 0xFFFFFF00];
        uint[] pixels = new uint[Apple2NtscSignal.PixelsPerLine];
        Apple2NtscSignal.DecodeHiResLine(bytes, pixels, palette);
        Assert.Equal(palette[0], pixels[40]);
        Assert.Equal(palette[1], pixels[220]);
        Assert.NotEqual(palette[0], pixels[140]);
        Assert.NotEqual(palette[1], pixels[140]);
    }

    [Theory]
    [InlineData(0, 0xFF000000u)]
    [InlineData(127, 0xFFFFFFFFu)]
    public void NtscDecoderPreservesBlackAndWhite(byte value, uint expected)
    {
        byte[] bytes = new byte[40];
        Array.Fill(bytes, value);
        uint[] pixels = new uint[Apple2NtscSignal.PixelsPerLine];
        uint[] palette = [0xFFFF0000, 0xFF00FF00, 0xFF0000FF, 0xFFFFFF00];
        Apple2NtscSignal.DecodeHiResLine(bytes, pixels, palette);
        Assert.Equal(expected, pixels[140]);
    }

    [Fact]
    public void NtscSignalDelaysHighBitByOneSampleAcrossByteBoundaries()
    {
        byte[] bytes = new byte[40];
        bytes[0] = 0xC0;
        bytes[1] = 0x01;
        byte[] samples = new byte[Apple2NtscSignal.SamplesPerLine];
        Apple2NtscSignal.WriteHiResLine(bytes, samples);
        Assert.Equal(0, samples[12]);
        Assert.Equal(1, samples[13]);
        Assert.Equal(1, samples[14]);
        Assert.Equal(1, samples[15]);
        Assert.Equal(0, samples[16]);
    }

    [Fact]
    public void MixedHiResSamplesTextMemoryOnEachScanline()
    {
        long cycle = 0;
        Apple2Bus bus = new(new byte[Apple2Bus.RomLength]);
        bus.SetCycleSource(() => cycle);
        bus.Write(0x0400 + 0x250, 0x81); // Text row 20.
        bus.Write(0xC050, 0);
        bus.Write(0xC053, 0);
        bus.Write(0xC057, 0);
        cycle = 65 * 160 + 25;
        bus.Write(0x0650, 0x82);
        cycle = 65 * 262 - 1;
        byte[] frame = new byte[192 * 40];
        Assert.True(bus.TryCopyScannedHiRes(frame, out bool mixed));
        Assert.True(mixed);
        Assert.Equal(0x81, frame[160 * 40]);
        Assert.Equal(0x82, frame[161 * 40]);
    }

    [Fact]
    public void MixedSwitchWithinScanlinePreservesEachColumnsMode()
    {
        long cycle = 0;
        Apple2Bus bus = new(new byte[Apple2Bus.RomLength]);
        bus.SetCycleSource(() => cycle);
        bus.Write(0x2000 + 0x250 + 11, 0x55);
        bus.Write(0x0400 + 0x250 + 11, 0x81);
        bus.Write(0xC050, 0); bus.Write(0xC057, 0);
        cycle = 65 * 160 + 35;
        bus.Write(0xC053, 0);
        cycle = 65 * 160 + 45;
        bus.Write(0xC052, 0);
        var state = bus.CaptureState();
        cycle = 65 * 262 - 1;
        byte[] frame = new byte[192 * 40], mask = new byte[192 * 40];
        Assert.True(bus.TryCopyScannedHiRes(frame, mask));
        int row = 160 * 40;
        Assert.Equal(0, mask[row + 10]);
        Assert.Equal(1, mask[row + 11]);
        Assert.Equal(1, mask[row + 20]);
        Assert.Equal(0, mask[row + 21]);
        Assert.Equal(0x81, frame[row + 11]);
        cycle = 65 * 160 + 45;
        bus.RestoreState(state);
        cycle = 65 * 262 - 1;
        byte[] restored = new byte[frame.Length], restoredMask = new byte[mask.Length];
        Assert.True(bus.TryCopyScannedHiRes(restored, restoredMask));
        Assert.Equal(frame, restored); Assert.Equal(mask, restoredMask);
    }

    [Fact]
    public void HiResScanningAllocatesNoMemory()
    {
        long cycle = 0;
        Apple2Bus bus = new(new byte[Apple2Bus.RomLength]);
        bus.SetCycleSource(() => cycle);
        bus.Write(0xC050, 0);
        bus.Write(0xC057, 0);
        byte[] frame = new byte[192 * 40];
        const int frameCycles = 65 * 262;
        cycle = frameCycles;
        Assert.True(bus.TryCopyScannedHiRes(frame));
        long best = long.MaxValue;
        for (int pass = 0; pass < 5; pass++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < 60; i++)
            {
                cycle += frameCycles;
                bus.TryCopyScannedHiRes(frame);
            }
            long elapsed = Stopwatch.GetTimestamp() - start;
            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - allocated);
            best = Math.Min(best, elapsed);
        }
        output.WriteLine($"HGR scan best-of-five: {Stopwatch.GetElapsedTime(0, best).TotalMilliseconds:F3} ms / 60 frames, 0 B allocated.");
    }

    [Fact]
    public void HiResSamplesMemoryAndPageSwitchAtTheVideoCycle()
    {
        long cycle = 0;
        Apple2Bus bus = new(new byte[Apple2Bus.RomLength]);
        bus.SetCycleSource(() => cycle);
        bus.Write(0x2000, 0x11);
        bus.Write(0x2001, 0x22);
        bus.Write(0x4001, 0x33);
        bus.Write(0xC050, 0);
        bus.Write(0xC057, 0);
        cycle = 25;
        bus.Write(0xC055, 0);
        cycle = 26;
        bus.Write(0x4001, 0x44);
        cycle = 65 * 262 - 1;
        byte[] frame = new byte[192 * 40];
        Assert.True(bus.TryCopyScannedHiRes(frame));
        Assert.Equal(0x11, frame[0]);
        Assert.Equal(0x33, frame[1]);
        Assert.Equal(0x44, bus.Peek(0x4001));
    }

    [Fact]
    public void ScannerResumesFromSnapshotDuringAFrame()
    {
        long cycle = 0;
        Apple2Bus bus = new(new byte[Apple2Bus.RomLength]);
        bus.SetCycleSource(() => cycle);
        bus.Write(0xC050, 0);
        bus.Write(0xC057, 0);
        bus.Write(0x2000, 0x55);
        cycle = 30;
        Apple2BusState state = bus.CaptureState();
        cycle = 65 * 262 - 1;
        byte[] expected = new byte[192 * 40];
        Assert.True(bus.TryCopyScannedHiRes(expected));
        cycle = 30;
        bus.RestoreState(state);
        cycle = 65 * 262 - 1;
        byte[] actual = new byte[192 * 40];
        Assert.True(bus.TryCopyScannedHiRes(actual));
        Assert.Equal(expected, actual);
    }
}
