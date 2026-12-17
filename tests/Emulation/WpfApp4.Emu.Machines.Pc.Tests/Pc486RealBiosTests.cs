using WpfApp4.Emu.Cpu.I80386;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Machines.Pc.Mapping;
using WpfApp4.Emu.Machines.Pc.Configuration;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>
/// Real Bochs legacy BIOS + FreeDOS 1.44 MB diagnostic floppy (<c>images/boot-floppies/freedos-486-diag.img</c>)
/// verifying 80386 vs 80486SX/DX/DX2 detection, CPUID, integrated FPU, and 486 instructions on live DOS boot.
/// </summary>
public sealed class Pc486RealBiosTests(ITestOutputHelper output)
{
    [LocalPcDiagnosticBootFact]
    public void FreeDosDiagFloppy_ShouldBootAndDetect80386() =>
        AssertBootAndDetect("pc386-vga", "80386", 20_000_000L, "CPU: Intel 80386 (AC=0)", "CPUID: NO", "FPU: ABSENT", null);

    [LocalPcDiagnosticBootFact]
    public void FreeDosDiagFloppy_ShouldBootAndDetect80486Sx() =>
        AssertBootAndDetect("pc486sx-vga", "80486sx", 25_000_000L, "CPU: Intel 80486 (AC=1)", "CPUID: NO", "FPU: ABSENT", "486 ISA: BSWAP/XADD/CMPXCHG OK");

    [LocalPcDiagnosticBootFact]
    public void FreeDosDiagFloppy_ShouldBootAndDetect80486Dx() =>
        AssertBootAndDetect("pc486dx-vga", "80486dx", 33_000_000L, "CPU: Intel 80486 (AC=1)", "CPUID: NO", "FPU: PRESENT (x87 OK)", "486 ISA: BSWAP/XADD/CMPXCHG OK");

    [LocalPcDiagnosticBootFact]
    public void FreeDosDiagFloppy_ShouldBootAndDetect80486Dx2() =>
        AssertBootAndDetect("pc486dx2-vga", "80486dx2", 66_000_000L, "CPU: Intel 80486 (AC=1)", "CPUID: YES Vendor=GenuineIntel", "FPU: PRESENT (x87 OK)", "486 ISA: BSWAP/XADD/CMPXCHG OK");

    private void AssertBootAndDetect(
        string profileId,
        string cpuModel,
        long clockHz,
        string expectedCpuLine,
        string expectedCpuidLine,
        string expectedFpuLine,
        string? expectedIsaLine)
    {
        var image = LocalPcDiagnosticBootFactAttribute.FloppyPath!;
        var vgaRom = PcTestSupport.FindRom("ibm-vga", "vgabios-lgpl-8086.bin")!;
        var configuration = PcModuleConfigurations.FindBasic(profileId)!;
        // Fit a 1.44 MB drive A for the diagnostic image, as in the application configurator.
        configuration = configuration with
        {
            Components = [.. configuration.Components.Select(component => component.Attachments?.ContainsKey("driveA") == true
                ? component with
                {
                    Attachments = new Dictionary<string, WpfApp4.Emu.Abstractions.Configuration.Machines.PlacedAttachment>(component.Attachments)
                    {
                        ["driveA"] = new(AttachmentIds.Floppy35144)
                    }
                }
                : component)]
        };
        var check = PcStartCheck.Run(configuration);
        Assert.True(check.CanStart);
        var mapping = check.Mapping!;
        Assert.Equal(cpuModel, mapping.Cpu);
        Assert.Equal(clockHz, mapping.ClockHz);
        var profile = new MachineProfile(profileId, mapping.Cpu, mapping.ClockHz, [], [], []);
        var hardware = mapping.Pc386! with { CmosDirectory = AtTestSupport.TempCmosDirectory() };
        Assert.True(hardware.VgaAdapter);
        var built = Pc386Machine.Create(
            profile,
            File.ReadAllBytes(LocalBochs386RomFactAttribute.Path!),
            hardware,
            File.ReadAllBytes(vgaRom));
        var bus = Assert.IsType<AtBus>(built.Machine.Bus);

        ((FloppyDriveSet)built.Devices["floppy"]).Drives[0].Insert(image, writable: false);
        built.Machine.Reset();

        var screen = string.Empty;
        for (long total = 0; total < 900_000_000 && !screen.Contains(@"A:\>", StringComparison.Ordinal); total += 20_000_000)
        {
            for (long chunk = 0; chunk < 20_000_000; chunk += 200_000) built.Machine.Run(200_000, CancellationToken.None);
            screen = ScreenText(bus);
        }

        output.WriteLine(screen);
        Assert.Contains(@"A:\>", screen, StringComparison.Ordinal);
        Assert.Contains("CPUCHK 486 Diagnostic", screen, StringComparison.Ordinal);
        Assert.Contains(expectedCpuLine, screen, StringComparison.Ordinal);
        Assert.Contains(expectedCpuidLine, screen, StringComparison.Ordinal);
        Assert.Contains(expectedFpuLine, screen, StringComparison.Ordinal);
        if (expectedIsaLine is not null)
            Assert.Contains(expectedIsaLine, screen, StringComparison.Ordinal);
        if (cpuModel == "80486dx2")
            Assert.Contains("CPUID.1 EAX=00000430 EDX=00000001", screen, StringComparison.Ordinal);
    }

    internal static string? FindBootFloppy(string file)
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, "images", "boot-floppies", file);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    private static string ScreenText(AtBus bus)
    {
        var cells = new byte[EgaAdapter.Columns * EgaAdapter.Rows];
        var attributes = new ushort[cells.Length];
        bus.Ega!.CopyFrameTo(cells, attributes);
        var text = new char[cells.Length + EgaAdapter.Rows];
        var index = 0;
        for (var row = 0; row < EgaAdapter.Rows; row++)
        {
            for (var column = 0; column < EgaAdapter.Columns; column++)
            {
                var value = cells[row * EgaAdapter.Columns + column];
                text[index++] = value is >= 0x20 and < 0x7F ? (char)value : ' ';
            }
            text[index++] = '\n';
        }
        return new string(text);
    }
}
