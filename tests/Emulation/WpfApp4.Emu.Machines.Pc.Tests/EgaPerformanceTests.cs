using System.Diagnostics;
using WpfApp4.Emu.Machines.Pc;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.Pc.Tests;

public sealed class EgaPerformanceTests(ITestOutputHelper output)
{
    [Theory]
    [Trait("Category", "Performance")]
    [InlineData(false)]
    [InlineData(true)]
    public void MemoryAccess_DoNotAllocate(bool graphics)
    {
        var ega = new EgaAdapter();
        if (graphics)
        {
            ega.Out(0x3C4, 4); ega.Out(0x3C5, 6);
            ega.Out(0x3C4, 2); ega.Out(0x3C5, 15);
            ega.Out(0x3CE, 5); ega.Out(0x3CF, 0);
            ega.Out(0x3CE, 6); ega.Out(0x3CF, 5);
        }
        var start = graphics ? 0xA0000u : 0xB8000u;
        void Work()
        {
            for (uint i = 0; i < 1_000_000; i++)
            {
                var address = start + (i & 0x3FFF);
                ega.WriteMemory(address, (byte)i);
                _ = ega.ReadMemory(address);
            }
        }
        Work();
        var best = double.MaxValue;
        var bytes = long.MaxValue;
        for (var run = 0; run < 5; run++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            var clock = Stopwatch.GetTimestamp();
            Work();
            best = Math.Min(best, Stopwatch.GetElapsedTime(clock).TotalMilliseconds);
            bytes = Math.Min(bytes, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        output.WriteLine($"{(graphics ? "graphics" : "text")}: {best:F2} ms/1M write+read, {bytes} B");
        Assert.Equal(0, bytes);
    }

    [Theory]
    [Trait("Category", "Performance")]
    [InlineData(320, 200)]
    [InlineData(640, 200)]
    [InlineData(640, 350)]
    public void GraphicsFrames_DoNotAllocate(int width, int height)
    {
        var ega = new EgaAdapter();
        static void Register(EgaAdapter card, ushort port, byte index, byte value)
        {
            card.Out(port, index);
            card.Out((ushort)(port + 1), value);
        }
        static void Attribute(EgaAdapter card, byte index, byte value)
        {
            card.In(0x3DA);
            card.Out(0x3C0, (byte)(index | 0x20));
            card.Out(0x3C0, value);
        }
        Register(ega, 0x3D4, 1, (byte)(width / 8 - 1));
        Register(ega, 0x3D4, 0x12, (byte)(height - 1));
        Register(ega, 0x3D4, 7, (byte)(0x10 | (((height - 1) >> 8) * 2)));
        Register(ega, 0x3D4, 0x13, (byte)(width / 16));
        Register(ega, 0x3D4, 0x18, 255);
        Register(ega, 0x3C4, 1, 1);
        Register(ega, 0x3C4, 4, 6);
        Register(ega, 0x3C4, 2, 15);
        Register(ega, 0x3CE, 5, 0);
        Register(ega, 0x3CE, 6, 5);
        Register(ega, 0x3CE, 8, 255);
        Attribute(ega, 0x12, 15);
        for (byte i = 0; i < 16; i++) Attribute(ega, i, i);
        for (uint i = 0; i < width * height / 8; i++) ega.WriteMemory(0xA0000 + i, (byte)(i * 71));
        var pixels = new byte[width * height];
        for (var i = 0; i < 12; i++) ega.CopyGraphicsFrameTo(pixels);

        var best = double.MaxValue;
        var bytes = long.MaxValue;
        for (var run = 0; run < 5; run++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            for (var i = 0; i < 100; i++) ega.CopyGraphicsFrameTo(pixels);
            best = Math.Min(best, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            bytes = Math.Min(bytes, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        output.WriteLine($"{width}x{height}: {best:F2} ms/100 frames, {100000 / best:F1} fps, {bytes} B");
        Assert.Equal(0, bytes);
    }
}
