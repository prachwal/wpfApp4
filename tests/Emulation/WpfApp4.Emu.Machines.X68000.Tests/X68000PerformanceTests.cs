using System.Diagnostics;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.X68000;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.X68000.Tests;

public sealed class X68000PerformanceTests(ITestOutputHelper output)
{
    [Fact]
    [Trait("Category", "Performance")]
    public void AdpcmPlaybackBestOfFive()
    {
        X68000Bus bus = new(X68000Profile.All[0], new byte[X68000Profile.IplRomBytes], new byte[X68000Profile.CgRomBytes]);
        bus.Write(0xE9A005, 8);
        bus.Write(0xE92003, 0x37); bus.Write(0xE92001, 2);
        bus.Adpcm.Advance(1_000_000);
        long best = long.MaxValue, bytes = long.MaxValue;
        for (int pass = 0; pass < 5; pass++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
            bus.Adpcm.Advance(1_000_000);
            best = Math.Min(best, Stopwatch.GetTimestamp() - start);
            bytes = Math.Min(bytes, GC.GetAllocatedBytesForCurrentThread() - allocated);
        }
        output.WriteLine($"MSM6258 playback 0.1s: {Stopwatch.GetElapsedTime(0, best).TotalMilliseconds:F2} ms / {bytes} B");
        Assert.Equal(0, bytes);
    }

    [Fact]
    [Trait("Category", "Performance")]
    public void OpmTriangleLfoBestOfFive()
    {
        X68000Opm opm = new();
        static void Write(X68000Opm device, byte register, byte value)
        { device.WriteAddress(register); device.WriteData(value); }
        Write(opm, 0x18, 0xFF); Write(opm, 0x19, 0xFF); Write(opm, 0x1B, 2);
        for (int channel = 0; channel < 8; channel++)
        {
            Write(opm, (byte)(0x20 + channel), 0xC7);
            Write(opm, (byte)(0x28 + channel), 0x49);
            Write(opm, (byte)(0x38 + channel), 0x70);
            for (int slot = 0; slot < 4; slot++) Write(opm, (byte)(0x80 + slot * 8 + channel), 31);
            Write(opm, 0x08, (byte)(0x78 | channel));
        }
        opm.Advance(1_000_000);
        long best = long.MaxValue, bytes = long.MaxValue;
        for (int pass = 0; pass < 5; pass++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
            opm.Advance(1_000_000);
            best = Math.Min(best, Stopwatch.GetTimestamp() - start);
            bytes = Math.Min(bytes, GC.GetAllocatedBytesForCurrentThread() - allocated);
        }
        output.WriteLine($"YM2151 triangle 0.1s: {Stopwatch.GetElapsedTime(0, best).TotalMilliseconds:F2} ms / {bytes} B");
        Assert.Equal(0, bytes);
    }

    [Fact]
    public void BusAdvanceBestOfFiveAllocatesZeroBytes()
    {
        X68000Bus bus = new(X68000Profile.All[0], new byte[X68000Profile.IplRomBytes], new byte[X68000Profile.CgRomBytes]);
        for (int i = 0; i < 10_000; i++) bus.Advance(10);
        long best = long.MaxValue;
        for (int pass = 0; pass < 5; pass++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < 1_000_000; i++) bus.Advance(10);
            long elapsed = Stopwatch.GetTimestamp() - start;
            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - allocated);
            best = Math.Min(best, elapsed);
        }
        output.WriteLine($"Release best-of-five bus.Advance(10): {Stopwatch.GetElapsedTime(0, best).TotalMilliseconds:F3} ms / 1M calls, 0 B allocated.");
    }

    [Fact]
    public void TvramRenderBestOfFiveAllocatesZeroBytes()
    {
        X68000Bus bus = new(X68000Profile.All[0], new byte[X68000Profile.IplRomBytes], new byte[X68000Profile.CgRomBytes]);
        uint[] frame = new uint[X68000Profile.Width * X68000Profile.Height];
        X68000TextVideo.Render(bus, frame);
        X68000TextVideo.Render(bus, frame);
        long best = long.MaxValue;
        for (int pass = 0; pass < 5; pass++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            X68000TextVideo.Render(bus, frame);
            long elapsed = Stopwatch.GetTimestamp() - start;
            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - allocated);
            best = Math.Min(best, elapsed);
        }
        output.WriteLine($"Release best-of-five TVRAM render: {Stopwatch.GetElapsedTime(0, best).TotalMilliseconds:F3} ms / 1024x1024 frame, 0 B allocated.");
    }
}
