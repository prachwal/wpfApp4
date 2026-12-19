using System.Diagnostics;
using WpfApp4.Emu.Devices.GameBoy;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Tests.Devices.GameBoy;

public sealed class GameBoyPpuPerformanceTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [Trait("Category", "Performance")]
    public void MeasureThirtyFramesWithTenObjects(bool isCgb, bool window)
    {
        var ppu = new GameBoyPpu(isCgb: isCgb);
        for (int i = 0; i < 10; i++)
        {
            ppu.WriteOamDma(i * 4, 16);
            ppu.WriteOamDma(i * 4 + 1, (byte)(8 + i * 12));
        }
        ppu.WriteRegister(0x4B, 7);
        ppu.WriteRegister(0x40, window ? (byte)0xB3 : (byte)0x93);
        const int dots = GameBoyPpu.DotsPerLine * GameBoyPpu.LinesPerFrame * 30;
        static void Run(GameBoyPpu device)
        {
            for (int i = 0; i < dots; i++) device.TickDot();
        }
        Run(ppu);
        long best = long.MaxValue;
        long bytes = 0;
        for (int i = 0; i < 5; i++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            Run(ppu);
            long elapsed = Stopwatch.GetTimestamp() - start;
            long allocation = GC.GetAllocatedBytesForCurrentThread() - allocated;
            if (elapsed < best) { best = elapsed; bytes = allocation; }
        }
        output.WriteLine($"30 frames, {(isCgb ? "CGB" : "DMG")}, 10 objects, window={window}: {Stopwatch.GetElapsedTime(0, best).TotalMilliseconds:F2} ms / {bytes} B");
    }
}
