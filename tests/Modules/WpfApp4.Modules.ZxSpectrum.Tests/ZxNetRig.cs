using System.IO;
using WpfApp4.Modules.ZxSpectrum.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Modules.ZxSpectrum.Tests;

/// <summary>Several Spectrums with Interface 1 on one ZX Net, typed at through their keyboards.</summary>
internal sealed class ZxNetRig : IDisposable
{
    // Keyboard matrix positions (half row, bit).
    private static readonly (int, int) Caps = (0, 0);
    private static readonly (int, int) Symbol = (7, 1);
    private static readonly (int, int) Enter = (6, 0);
    private static readonly (int, int) Space = (7, 0);
    private static readonly (int, int)[] Digits = [(4, 0), (3, 0), (3, 1), (3, 2), (3, 3)];

    private ZxNetRig(Spectrum[] machines) => Machines = machines;

    public Spectrum[] Machines { get; }

    /// <summary>Booted machines at their BASIC prompt with the cable plugged in; null when the ROMs are missing.</summary>
    public static ZxNetRig? Create(params string[] models)
    {
        if (FindRom("if1-2.rom") is not { } romPath)
        {
            return null;
        }

        byte[] rom = File.ReadAllBytes(romPath);
        ZxNetRig rig = new([.. models.Select(model => new Spectrum(model, rom))]);
        if (rig.Machines.Any(machine => !machine.Session.HasValidRoms))
        {
            rig.Dispose();
            return null;
        }

        rig.Frames(200);
        foreach (Spectrum machine in rig.Machines)
        {
            if (machine.Is128)
            {
                rig.Press(machine, Caps, (4, 4)); // cursor down to "128 BASIC"
                rig.Press(machine, Enter);
                rig.Frames(150);
            }

            Assert.True(machine.ViewModel.SetExpansionAttached("zxnet", true));
        }

        return rig;
    }

    /// <summary>The machine that hit a breakpoint; no frames run while one is stopped, as its loop would not.</summary>
    public Spectrum? Stopped { get; set; }

    public void Frames(int count)
    {
        for (int i = 0; i < count && Stopped is null; i++)
        {
            foreach (Spectrum machine in Machines)
            {
                if (machine.Session.StepAndPublishFrame())
                {
                    Stopped = machine;
                    return;
                }
            }
        }
    }

    public void RunUntil(Func<bool> done)
    {
        for (int waited = 0; waited < 60 && !done(); waited++)
        {
            Frames(50);
        }

        Frames(100);
    }

    public void Press(Spectrum machine, params (int Row, int Column)[] chord)
    {
        Array.ForEach(chord, key => machine.Session.SetKey(key.Row, key.Column, true));
        Frames(6);
        Array.ForEach(chord, key => machine.Session.SetKey(key.Row, key.Column, false));
        Frames(8);
    }

    /// <summary>BREAK (CAPS SHIFT + SPACE) stops a LOAD that waits on the net.</summary>
    public void Break(Spectrum machine)
    {
        Press(machine, Caps, Space);
        Frames(150);
    }

    public void SetStation(Spectrum machine, int station)
    {
        if (machine.Is128)
        {
            Line(machine, $"FORMAT \"n\";{station}");
            return;
        }

        Press(machine, Caps, Symbol); // extended mode
        Press(machine, Symbol, Digits[0]); // FORMAT
        NetName(machine);
        Press(machine, Digits[station]);
        Press(machine, Enter);
        Frames(150);
    }

    public void EnterLine(Spectrum machine, int number)
    {
        if (machine.Is128)
        {
            Line(machine, $"{number} REM line {number} over the net");
            return;
        }

        Press(machine, Digits[number / 10]);
        Press(machine, Digits[0]);
        Press(machine, (2, 2)); // REM in keyword mode
        foreach ((int, int) key in new[] { (6, 4), (2, 2), (6, 1), (6, 1), (5, 1) }) // "hello"
        {
            Press(machine, key);
        }

        Press(machine, Enter);
        Frames(100);
    }

    /// <summary>LOAD *"n";station, which then waits on the net.</summary>
    public void Load(Spectrum machine, int from)
    {
        if (machine.Is128)
        {
            Line(machine, $"LOAD *\"n\";{from}", 30);
            return;
        }

        Press(machine, (6, 3)); // J: LOAD
        Press(machine, Symbol, (7, 4)); // *
        NetName(machine);
        Press(machine, Digits[from]);
        Press(machine, Enter);
    }

    public void Save(Spectrum machine, int to)
    {
        if (machine.Is128)
        {
            Line(machine, $"SAVE *\"n\";{to}", 30);
            return;
        }

        Press(machine, (1, 1)); // S: SAVE
        Press(machine, Symbol, (7, 4)); // *
        NetName(machine);
        Press(machine, Digits[to]);
        Press(machine, Enter);
    }

    public static void AssertNoBasicError(params Spectrum[] machines)
    {
        foreach (Spectrum machine in machines)
        {
            Assert.Equal(0xFF, machine.Session.ReadMemory(23610, 1)[0]); // ERR_NR: 0 OK
        }
    }

    // "n";
    private void NetName(Spectrum machine)
    {
        Press(machine, Symbol, (5, 0)); // "
        Press(machine, (7, 3)); // n
        Press(machine, Symbol, (5, 0)); // "
        Press(machine, Symbol, (5, 1)); // ;
    }

    // The 128 editor takes keywords spelled out. It redraws after a report and drops keys meanwhile.
    private void Line(Spectrum machine, string text, int then = 120)
    {
        machine.Session.TypeAscii(text[..1]);
        Frames(100);
        machine.Session.TypeAscii(text[1..] + "\r");
        Frames((text.Length * 10) + then);
    }

    public void Dispose() => Array.ForEach(Machines, machine => machine.Dispose());

    public static string? FindRom(string name)
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string path = Path.Combine(directory.FullName, "roms", "zxspectrum", name);
            if (File.Exists(path))
            {
                return path;
            }
        }

        return null;
    }

    internal sealed class Spectrum : IDisposable
    {
        public Spectrum(string model, byte[] interface1Rom)
        {
            Is128 = model == "zx128";
            Session.SetInterface1Rom(interface1Rom);
            ViewModel = new ZxSpectrumViewModel(Session, new ZxSpectrumViewModelTests.StubUserSettingsService(), new ZxSpectrumViewModelTests.StubLocalizationService());
            _ = ViewModel.Stop();
            Assert.True(ViewModel.SelectProfile(model));
            _ = ViewModel.Stop();
            Assert.True(ViewModel.SetExpansionAttached("interface1", true));
            _ = ViewModel.Stop();
            _ = ViewModel.Reset();
            _ = ViewModel.Stop();
        }

        public bool Is128 { get; }

        public ZxSpectrumEmulatorSession Session { get; } = new();

        public ZxSpectrumViewModel ViewModel { get; }

        /// <summary>The BASIC program area, from PROG up to VARS.</summary>
        public byte[] Program()
        {
            int start = Word(23635);
            int end = Word(23627);
            return end > start ? Session.ReadMemory((ushort)start, end - start) : [];
        }

        private int Word(ushort address)
        {
            byte[] bytes = Session.ReadMemory(address, 2);
            return bytes[0] | (bytes[1] << 8);
        }

        public void Dispose()
        {
            ViewModel.Dispose();
            Session.Dispose();
        }
    }
}
