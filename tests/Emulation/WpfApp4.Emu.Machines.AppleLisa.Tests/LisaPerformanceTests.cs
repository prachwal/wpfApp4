using System.Diagnostics;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Machines.AppleLisa;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.AppleLisa.Tests;

public sealed class LisaPerformanceTests(ITestOutputHelper output)
{
    [Fact]
    public void VideoFrameRenderBestOfFiveAllocatesZeroBytes()
    {
        byte[] ram = new byte[512 * 1024];
        LisaVideo video = new();
        for (int i = 0; i < 10; i++) video.Render(ram, 0);
        long best = long.MaxValue;
        for (int pass = 0; pass < 5; pass++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            for (int frame = 0; frame < 100; frame++) video.Render(ram, 0);
            long elapsed = Stopwatch.GetTimestamp() - start;
            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - allocated);
            best = Math.Min(best, elapsed);
        }
        output.WriteLine($"Release best-of-5: {Stopwatch.GetElapsedTime(0, best).TotalMilliseconds:F3} ms / 100 frames, 0 B allocated.");
    }

    [Fact]
    public void MachineRunBestOfFiveWithVblankDisabled()
    {
        byte[] rom = new byte[0x4000];
        rom[0x10] = 0x60; rom[0x11] = 0xFE; // BRA.S to itself.
        AppleLisaMachine machine = AppleLisaMachine.Create(AppleLisaProfile.All[0], rom);
        Cpu68000 cpu = (Cpu68000)machine.Machine.Cpu;
        for (int pass = 0; pass < 2; pass++)
        {
            cpu.SetRegister("PC", 0x10);
            _ = machine.Machine.Run(30_000_000, CancellationToken.None);
        }

        long best = long.MaxValue;
        for (int pass = 0; pass < 5; pass++)
        {
            cpu.SetRegister("PC", 0x10);
            long start = Stopwatch.GetTimestamp();
            _ = machine.Machine.Run(30_000_000, CancellationToken.None);
            best = Math.Min(best, Stopwatch.GetTimestamp() - start);
        }
        output.WriteLine($"Release best-of-5: {Stopwatch.GetElapsedTime(0, best).TotalMilliseconds:F3} ms / 30,000,000 CPU cycles with VBL disabled.");
    }
}
