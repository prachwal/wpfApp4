using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>Boot prawdziwego GLaBIOS z dyskietką DOS 360 KB do znaku zachęty A&gt; i polecenia VER.</summary>
public sealed class PcDosBootTests
{
    private const string GlaBios = "ibm-pc-5150-glabios.rom";
    private const long MaxCycles = 1_000_000_000;

    [LocalRomFact(GlaBios)]
    public void Boot_DosFloppy360_ReachesPromptAndRunsVer()
    {
        var dos = PcTestSupport.FindDos360Image();
        if (dos is null)
        {
            return; // brak lokalnego obrazu DOS 360 KB (WPFAPP4_PC_DOS360 lub znana lokalna kopia)
        }

        var image = File.ReadAllBytes(LocalRoms.Find(GlaBios)!);
        var profile = new MachineProfile(PcMachine.ProfileName, "8086", PcMachine.ClockHz, [], [], []);
        var built = PcMachine.Create(profile, image);
        var video = (PcVideo)built.Devices["video"];
        var bus = (PcBus)built.Machine.Bus;
        var floppy = (FloppyDriveSet)built.Devices["floppy"];
        floppy.Drives[0].Insert(dos, writable: false);

        // GLaBIOS bez zegara RTC pyta o datę i godzinę; operator odpowiada na klawiaturze XT, potem DOS ładuje się do A>.
        var dateAnswered = false;
        var timeAnswered = false;
        var screen = string.Empty;
        for (var step = 0; step < 4; step++)
        {
            screen = Run(built.Machine, video, MaxCycles, text => text.Contains("A>", StringComparison.Ordinal)
                || (!dateAnswered && text.Contains("Enter new date", StringComparison.Ordinal))
                || (!timeAnswered && text.Contains("Enter new time", StringComparison.Ordinal)));
            if (screen.Contains("A>", StringComparison.Ordinal)) break;
            if (!dateAnswered && screen.Contains("Enter new date", StringComparison.Ordinal))
            {
                TypeLine(bus, "01-01-80");
                dateAnswered = true;
            }
            else if (!timeAnswered && screen.Contains("Enter new time", StringComparison.Ordinal))
            {
                TypeLine(bus, "12:00:00");
                timeAnswered = true;
            }
        }
        screen.Should().Contain("A>", "boot DOS z dyskietki 360 KB powinien dojść do znaku zachęty");

        TypeLine(bus, "VER");
        screen = Run(built.Machine, video, 300_000_000, text => text.Contains("Version", StringComparison.OrdinalIgnoreCase));
        screen.Should().Contain("Version 3.30");
    }

    private static void TypeLine(PcBus bus, string text)
    {
        foreach (var c in text) bus.TypeCharacter((byte)c);
        bus.TypeCharacter((byte)'\r');
    }

    private static string Run(Machine machine, PcVideo video, long maxCycles, Func<string, bool> done)
    {
        var screen = string.Empty;
        while (machine.TotalCpuCycles < maxCycles)
        {
            machine.Run(2_000_000, CancellationToken.None);
            screen = PcTestSupport.ScreenText(video);
            if (done(screen)) break;
        }
        return screen;
    }
}
