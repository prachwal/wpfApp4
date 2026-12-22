using System.Text;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc.Tests;

public sealed class Atlas286FactAttribute : FactAttribute
{
    public Atlas286FactAttribute()
    {
        foreach (var key in new[] { "WPFAPP4_ATLAS286_BIOS", "WPFAPP4_ATLAS286_HDD" })
            if (!File.Exists(Environment.GetEnvironmentVariable(key))) { Skip = $"Set {key} to a local test file."; return; }
        if (PcTestSupport.FindRom("ibm-ega", "ibm-ega-option.rom") is null) Skip = "Missing local EGA option ROM.";
    }
}

public sealed class PcAtAtlas286Tests
{
    [Atlas286Fact]
    public void LocalAtlas286_BootsDosAndRunsInt15Services()
    {
        var directory = Directory.CreateTempSubdirectory("wpfapp4-atlas286-").FullName;
        var copy = Path.Combine(directory, "boot.img");
        try
        {
            File.Copy(Environment.GetEnvironmentVariable("WPFAPP4_ATLAS286_HDD")!, copy);
            var bios = File.ReadAllBytes(Environment.GetEnvironmentVariable("WPFAPP4_ATLAS286_BIOS")!);
            var ega = File.ReadAllBytes(PcTestSupport.FindRom("ibm-ega", "ibm-ega-option.rom")!);
            var profile = new MachineProfile(PcAtMachine.ProfileName, "80286", PcAtMachine.ClockHz, [], [], []);
            var built = PcAtMachine.Create(profile, bios, new PcAtHardware(CmosDirectory: directory), egaBios: ega);
            var bus = (AtBus)built.Machine.Bus;
            try
            {
                var (c, h, s) = RawHardDiskImage.DetectGeometry(new FileInfo(copy).Length);
                var type = AtFixedDiskTypes.TypeFor(c, h, s);
                if (type == 0) AtFixedDiskTypes.WriteCmos(bus.Cmos, c, h, s);
                else bus.Cmos.SetFixedDiskType((byte)(type << 4));
                bus.HardDriveC.Insert(copy, writable: true);
                built.Machine.Reset();
                var cells = new byte[EgaAdapter.Columns * EgaAdapter.Rows];
                var attrs = new ushort[cells.Length];
                var stage = 0;
                for (long cycles = 0; cycles < 300_000_000; cycles += 1_000_000)
                {
                    built.Machine.Run(1_000_000, CancellationToken.None);
                    bus.Ega!.CopyFrameTo(cells, attrs);
                    var screen = Encoding.ASCII.GetString(cells);
                    if (stage == 0 && screen.Contains("C:\\>", StringComparison.Ordinal)) { Send("ATBIOS"); stage = 1; }
                    else if (stage == 1 && screen.Contains("INT15/87 OK", StringComparison.Ordinal))
                    {
                        Assert.Contains("INT15/88 KiB: 0400", screen, StringComparison.Ordinal);
                        Send("AT89");
                        stage = 2;
                    }
                    else if (stage == 2 && bus.Read(0xB8000) == 'P' && bus.Read(0xB8002) == 'M')
                    {
                        var marker = new string(Enumerable.Range(0, 7).Select(i => (char)bus.Read((uint)(0xB8000 + i * 2))).ToArray());
                        Assert.Equal("PM89 OK", marker);
                        return;
                    }
                }
                Assert.Fail($"Atlas boot/INT15 test stopped at stage {stage}: {Encoding.ASCII.GetString(cells)}");

                void Send(string command)
                {
                    foreach (var ch in command + "\r") Assert.True(bus.KeyboardInput.TryEnqueueInput((byte)ch));
                }
            }
            finally { bus.HardDriveC.Dispose(); }
        }
        finally { Directory.Delete(directory, recursive: true); }
    }
}
