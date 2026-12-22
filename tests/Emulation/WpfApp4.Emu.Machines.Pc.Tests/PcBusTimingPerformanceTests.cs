using System.Diagnostics;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Runtime.Profiles;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.Pc.Tests;

public sealed class PcBusTimingPerformanceTests(ITestOutputHelper output)
{
    [Theory]
    [Trait("Category", "Performance")]
    [InlineData(false)]
    [InlineData(true)]
    public void PcBusAndCgaRead_RunWarmBestOfFive(bool exact)
    {
        var bios = new byte[65536];
        // MOV AX,B800h; MOV DS,AX; MOV AL,[0000h]; JMP back to the read.
        new byte[] { 0xB8, 0x00, 0xB8, 0x8E, 0xD8, 0xA0, 0x00, 0x00, 0xEB, 0xFB }.CopyTo(bios, 0);
        new byte[] { 0xEA, 0x00, 0x00, 0x00, 0xF0 }.CopyTo(bios, 0xFFF0);
        var built = PcMachine.Create(new MachineProfile("pc-timing-bench", "8086", PcMachine.ClockHz, [], [], []),
            bios, new PcHardware(DriveB: false, ExactTiming: exact,
                Timing: new BoardTiming(true, new DramRefreshTiming(true, 4), new CgaWaitTiming("slots", 5.8125))));
        var bus = (PcBus)built.Machine.Bus;
        built.Machine.Reset();

        void Run() => built.Machine.Run(3_000_000, CancellationToken.None);
        void Read() { for (var i = 0; i < 1_000_000; i++) _ = bus.Read(0xB8000); }
        void Advance() { for (var i = 0; i < 5_000_000; i++) bus.Advance(6); }
        Measure("CPU CGA read 3 M cycles", Run);
        Measure("CGA memory reads x 1 M", Read);
        Measure("Advance(6) x 5 M", Advance);
    }

    private void Measure(string name, Action body)
    {
        body();
        var best = double.MaxValue;
        var bytes = long.MaxValue;
        for (var i = 0; i < 5; i++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            body();
            var elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            bytes = Math.Min(bytes, GC.GetAllocatedBytesForCurrentThread() - before);
            best = Math.Min(best, elapsed);
        }
        output.WriteLine($"{name}: best of 5 {best:F2} ms, {bytes} B");
        Assert.Equal(0, bytes);
    }
}
