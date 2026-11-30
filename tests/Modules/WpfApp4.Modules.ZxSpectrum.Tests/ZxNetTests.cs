using System.IO;
using WpfApp4.Emu.Machines.ZxSpectrum;
using WpfApp4.Modules.ZxSpectrum.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Modules.ZxSpectrum.Tests;

// One ZX Net per process, like one cable: tests that plug into it must not run side by side.
[Collection("ZxNet")]
public sealed class ZxNetTests
{
    private const ushort NetPort = 0xF7;
    private const ushort ControlPort = 0xEF;

    private sealed class SharedLine : IZxNetLine
    {
        public bool OtherDrives { get; set; }

        public bool OwnDrives { get; private set; }

        public bool IsActive => OwnDrives || OtherDrives;

        public void Drive(bool active) => OwnDrives = active;
    }

    private static byte Read(ZxInterface1 interface1)
    {
        Assert.True(interface1.TryRead(NetPort, out byte value));
        return value;
    }

    /// <summary>The levels as the Interface 1 ROM uses them: it releases the line with 1 and reads 1 while it is held.</summary>
    [Fact]
    public void NetPort_DrivesInverted_AndReadsTheWiredLine()
    {
        ZxInterface1 interface1 = new(new byte[ZxInterface1.RomLength]);
        Assert.Equal(0, Read(interface1) & 1); // nothing plugged in, nothing driven: resting

        SharedLine line = new();
        interface1.NetLine = line;
        _ = interface1.TryWrite(NetPort, 0x00);
        Assert.True(line.OwnDrives);
        Assert.Equal(1, Read(interface1) & 1);
        _ = interface1.TryWrite(NetPort, 0x01);
        Assert.False(line.OwnDrives);
        Assert.Equal(0, Read(interface1) & 1);

        line.OtherDrives = true;
        Assert.Equal(1, Read(interface1) & 1);

        // COMMS DATA high routes $F7 to RS-232: the network output keeps its state.
        _ = interface1.TryWrite(ControlPort, 0xEF);
        _ = interface1.TryWrite(NetPort, 0x00);
        Assert.False(line.OwnDrives);
    }

    [Fact]
    public void WaitBit_HoldsOnlyWhileTheLineIsActiveAtTheWrite()
    {
        ZxInterface1 interface1 = new(new byte[ZxInterface1.RomLength]);
        SharedLine line = new() { OtherDrives = true };
        interface1.NetLine = line;

        _ = interface1.TryWrite(ControlPort, 0xEE); // WAIT bit high
        Assert.False(interface1.IsWaitingForNet);
        _ = interface1.TryWrite(ControlPort, 0xCE); // the ROM's INPAK
        Assert.True(interface1.IsWaitingForNet);
        interface1.EndNetWait();

        line.OtherDrives = false;
        _ = interface1.TryWrite(ControlPort, 0xCE);
        Assert.False(interface1.IsWaitingForNet);
    }

    [Fact]
    public void Cable_NeedsAnInterface1_AndLeavesWithIt()
    {
        using ZxSpectrumEmulatorSession session = new();
        session.SetInterface1Rom(new byte[ZxInterface1.RomLength]);
        using ZxSpectrumViewModel vm = new(session, new ZxSpectrumViewModelTests.StubUserSettingsService(), new ZxSpectrumViewModelTests.StubLocalizationService());
        _ = vm.Stop();
        Assert.True(vm.SelectProfile("zx48"));

        Assert.False(vm.SetExpansionAttached("zxnet", true));
        Assert.True(vm.SetExpansionAttached("interface1", true));
        long cycles = session.TotalCycles;
        Assert.True(vm.SetExpansionAttached("zxnet", true));
        Assert.True(vm.IsZxNetConnected);
        Assert.Equal(cycles, session.TotalCycles); // a lead, not an expansion card: no reset

        Assert.True(vm.SetExpansionAttached("interface1", false));
        Assert.False(vm.IsZxNetConnected);
        Assert.False(session.IsNetCableAttached);
    }

    /// <summary>
    /// The proof of the hardware model: the real Interface 1 ROM sends a BASIC program from one Spectrum to another,
    /// with its own scout, headers, checksums and acknowledgements. The program is longer than one 255-byte block.
    /// Skipped when the ROMs, which are not in the repository, are missing.
    /// </summary>
    [Theory]
    [InlineData("if1-2.rom", true)]
    [InlineData("if1-1.rom", true)]
    [InlineData("if1-2.rom", false)] // the control: without the cable nothing arrives
    public void TheInterface1Rom_SendsAProgramToAnotherSpectrum(string romName, bool cable)
    {
        if (FindRom(romName) is not { } romPath)
        {
            return;
        }

        byte[] rom = File.ReadAllBytes(romPath);
        using Spectrum sender = new(rom);
        using Spectrum receiver = new(rom);
        if (!sender.Session.HasValidRoms)
        {
            return;
        }

        Spectrum[] both = [sender, receiver];
        void Frames(int count)
        {
            for (int i = 0; i < count; i++)
            {
                foreach (Spectrum machine in both)
                {
                    _ = machine.Session.StepAndPublishFrame();
                }
            }
        }

        // The 128 editor takes keywords spelled out. It redraws after a report and drops keys meanwhile.
        void Line(Spectrum machine, string text, int then = 120)
        {
            machine.Session.TypeAscii(text[..1]);
            Frames(100);
            machine.Session.TypeAscii(text[1..] + "\r");
            Frames((text.Length * 10) + then);
        }

        Frames(200);
        foreach (Spectrum machine in both)
        {
            foreach ((int Row, int Column)[] chord in new[] { new[] { (0, 0), (4, 4) }, [(6, 0)] }) // cursor down, ENTER: "128 BASIC"
            {
                Array.ForEach(chord, key => machine.Session.SetKey(key.Row, key.Column, true));
                Frames(6);
                Array.ForEach(chord, key => machine.Session.SetKey(key.Row, key.Column, false));
                Frames(10);
            }

            Frames(150);
            if (cable)
            {
                Assert.True(machine.ViewModel.SetExpansionAttached("zxnet", true));
            }
        }

        Line(sender, "FORMAT \"n\";1");
        Line(receiver, "FORMAT \"n\";2");
        for (int line = 10; line <= 60; line += 10)
        {
            Line(sender, $"{line} REM station one says hello number {line} over the net");
        }

        byte[] sent = sender.Program();
        Assert.InRange(sent.Length, 256, 2000);
        Assert.Empty(receiver.Program());

        Line(receiver, "LOAD *\"n\";1", 30);
        Line(sender, "SAVE *\"n\";2", 30);
        for (int waited = 0; waited < 40 && !receiver.Program().AsSpan().SequenceEqual(sent); waited++)
        {
            Frames(50);
        }

        if (cable)
        {
            Assert.Equal(sent, receiver.Program());
            Frames(100);
            Assert.Equal((0xFF, 0xFF), (sender.Session.ReadMemory(23610, 1)[0], receiver.Session.ReadMemory(23610, 1)[0])); // ERR_NR: 0 OK
        }
        else
        {
            Assert.Empty(receiver.Program());
        }
    }

    private sealed class Spectrum : IDisposable
    {
        public Spectrum(byte[] interface1Rom)
        {
            Session.SetInterface1Rom(interface1Rom);
            ViewModel = new ZxSpectrumViewModel(Session, new ZxSpectrumViewModelTests.StubUserSettingsService(), new ZxSpectrumViewModelTests.StubLocalizationService());
            _ = ViewModel.Stop();
            Assert.True(ViewModel.SelectProfile("zx128"));
            _ = ViewModel.Stop();
            Assert.True(ViewModel.SetExpansionAttached("interface1", true));
            _ = ViewModel.Stop();
            _ = ViewModel.Reset();
            _ = ViewModel.Stop();
        }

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

    private static string? FindRom(string name)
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
}
