using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.Pc.Tests;

public sealed class LocalPcAtIdleFactAttribute : FactAttribute
{
    public LocalPcAtIdleFactAttribute()
    {
        var image = Environment.GetEnvironmentVariable("WPFAPP4_PC_AT_IDLE_HDD");
        if (string.IsNullOrWhiteSpace(image) || !File.Exists(image)) Skip = "Set WPFAPP4_PC_AT_IDLE_HDD to a bootable AT HDD image.";
        else if (LocalAtRoms.Find("ibm-pc-at-5170-bios.rom") is null) Skip = "Missing local 5170 BIOS.";
        else if (PcTestSupport.FindRom("ibm-ega", "ibm-ega-option.rom") is null) Skip = "Missing local EGA option ROM.";
    }
}

public sealed class PcAtIdlePerformanceTests(ITestOutputHelper output)
{
    [LocalPcAtIdleFact]
    [Trait("Category", "Performance")]
    public void PcAtIdle_BootedDos_RunCyclesAndTime()
    {
        var image = Environment.GetEnvironmentVariable("WPFAPP4_PC_AT_IDLE_HDD")!;
        var bios = File.ReadAllBytes(LocalAtRoms.Find("ibm-pc-at-5170-bios.rom")!);
        var ega = File.ReadAllBytes(PcTestSupport.FindRom("ibm-ega", "ibm-ega-option.rom")!);
        var directory = Directory.CreateTempSubdirectory("wpfapp4-pc-at-idle-").FullName;
        var copy = Path.Combine(directory, "boot.img");
        try
        {
            File.Copy(image, copy);
            var geometry = RawHardDiskImage.DetectGeometry(new FileInfo(copy).Length);
            var type = AtFixedDiskTypes.TypeFor(geometry.Cylinders, geometry.Heads, geometry.Sectors);
            Assert.NotEqual((byte)0, type);
            var profile = new MachineProfile(PcAtMachine.ProfileName, "80286", PcAtMachine.ClockHz, [], [], []);
            var built = PcAtMachine.Create(profile, bios, hardware: new PcAtHardware(ExactTiming: false, CmosDirectory: directory), egaBios: ega);
            var bus = (AtBus)built.Machine.Bus;
            try
            {
                bus.Cmos.SetFixedDiskType((byte)(type << 4));
                bus.HardDriveC.Insert(copy, writable: true);
                built.Machine.Reset();
                var cells = new byte[EgaAdapter.Columns * EgaAdapter.Rows];
                var attributes = new ushort[cells.Length];
                var booted = false;
                for (var cycles = 0; cycles < 900_000_000; cycles += 200_000)
                {
                    built.Machine.Run(200_000, CancellationToken.None);
                    if (cycles % 20_000_000 != 0) continue;
                    bus.Ega!.CopyFrameTo(cells, attributes);
                    if (Encoding.ASCII.GetString(cells).Contains("C:\\>", StringComparison.Ordinal)) { booted = true; break; }
                }
                Assert.True(booted, "DOS did not reach C:\\> within the boot budget.");
                output.WriteLine($"pc-at-idle: BIOS SHA256 {Convert.ToHexString(SHA256.HashData(bios))}, HDD SHA256 {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(image)))}");
                built.Machine.Run(1_000_000, CancellationToken.None); // warm-up at the DOS prompt
                for (var run = 1; run <= 5; run++)
                {
                    var allocated = GC.GetAllocatedBytesForCurrentThread();
                    var start = Stopwatch.GetTimestamp();
                    var result = built.Machine.Run(3_000_000, CancellationToken.None);
                    var elapsed = Stopwatch.GetElapsedTime(start);
                    allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
                    Assert.Equal(StopReason.BudgetReached, result.Reason);
                    Assert.True(result.CyclesExecuted >= 3_000_000);
                    output.WriteLine($"run {run}: {result.CyclesExecuted} cycles, {elapsed.TotalMilliseconds:F3} ms, {allocated} B");
                }
            }
            finally { bus.HardDriveC.Dispose(); }
        }
        finally
        {
            if (File.Exists(copy)) File.Delete(copy);
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }
}
