using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>Stacja A: przyjmuje obrazy 160 KB–1,44 MB po rozmiarze; klawisze funkcyjne F1–F10 jako kody set 1 (make/break).</summary>
public sealed class PcFloppyAndKeyboardTests : IDisposable
{
    private readonly List<string> _files = [];

    public void Dispose()
    {
        foreach (var file in _files)
        {
            if (File.Exists(file)) File.Delete(file);
            if (File.Exists(file + ".bak")) File.Delete(file + ".bak");
        }
    }

    private static BuiltMachine Build()
    {
        var bios = new byte[0x10000];
        Array.Fill(bios, (byte)0xF4); // HLT
        var built = PcMachine.Create(new MachineProfile(PcMachine.ProfileName, "8086", PcMachine.ClockHz, [], [], []), bios);
        var bus = (PcBus)built.Machine.Bus;
        bus.Out(0x63, 0x99); // Configure PPI as the BIOS does.
        bus.Out(0x61, 0x40);
        return built;
    }

    private string SyntheticImage(long size)
    {
        var path = Path.Combine(Path.GetTempPath(), $"pc-{Guid.NewGuid():N}.img");
        _files.Add(path);
        File.WriteAllBytes(path, new byte[size]);
        return path;
    }

    [Theory]
    [InlineData(368_640, "ibm-360")]
    [InlineData(737_280, "ibm-720")]
    [InlineData(1_228_800, "ibm-1200")]
    [InlineData(1_474_560, "ibm-1440")]
    public void DriveA_ShouldAcceptImageBySizeAndDetectFormat(long size, string formatId)
    {
        var drive = (IFloppyDrive)((FloppyDriveSet)Build().Devices["floppy"]).Drives[0];

        drive.Insert(SyntheticImage(size), writable: false);

        drive.HasDisk.Should().BeTrue();
        drive.Format!.Id.Should().Be(formatId);
    }

    [Fact]
    public void DriveA_ShouldRejectImageOfUnknownSize()
    {
        var drive = (IFloppyDrive)((FloppyDriveSet)Build().Devices["floppy"]).Drives[0];

        var act = () => drive.Insert(SyntheticImage(100_000), writable: false);

        act.Should().Throw<InvalidDataException>();
        drive.HasDisk.Should().BeFalse();
    }

    [Fact]
    public void FunctionKeys_F1ToF10_ShouldSendMakeThenBreakCodesOfSet1()
    {
        // F1 = 3Bh … F10 = 44h; puszczenie wysyła kod z bitem 7 (IBM PC Technical Reference, tabela kodów klawiatury).
        var bus = (PcBus)Build().Machine.Bus;

        for (byte make = 0x3B; make <= 0x44; make++)
        {
            ReceiveAfterKey(bus, () => bus.SetKey(make, down: true)).Should().Equal(make);
            ReceiveAfterKey(bus, () => bus.SetKey(make, down: false)).Should().Equal((byte)(make | 0x80));
        }
    }

    [Theory]
    [InlineData((byte)0x48)] // Up
    [InlineData((byte)0x50)] // Down
    [InlineData((byte)0x4B)] // Left
    [InlineData((byte)0x4D)] // Right
    public void ArrowKeys_OnTheXtKeyboard_AreNumericPadScanCodesWithoutTheE0Prefix(byte make)
    {
        // The 83-key keyboard has no separate arrows: they are the numeric pad keys 48h/50h/4Bh/4Dh, single bytes (IBM 5150/5160 Technical Reference, keyboard scan codes).
        var bus = (PcBus)Build().Machine.Bus;

        ReceiveAfterKey(bus, () => bus.SetKey(make, down: true)).Should().Equal(make);
        ReceiveAfterKey(bus, () => bus.SetKey(make, down: false)).Should().Equal((byte)(make | 0x80));
    }

    [Fact]
    public void TypeCharacter_ShouldStillSendMakeAndBreakForLetters()
    {
        var bus = (PcBus)Build().Machine.Bus;

        var codes = ReceiveAfterKey(bus, () => bus.TypeCharacter((byte)'a'), count: 2);

        codes.Should().Equal(0x1E, 0x9E);
    }

    /// <summary>Po wpisaniu klawisza PPI dostaje kody; zwraca to, co odczytał port 60h w pętli (jak w teście PcBusTests).</summary>
    private static List<byte> ReceiveAfterKey(PcBus bus, Action press, int count = 1)
    {
        press();
        var codes = new List<byte>();
        for (var cycle = 0; cycle < 400_000 && codes.Count < count; cycle += 1_000)
        {
            bus.Advance(1_000);
            var value = bus.In(0x60);
            if (value == 0) continue;
            codes.Add(value);
            bus.Out(0x61, 0xC0); // Clear the keyboard latch.
            bus.Out(0x61, 0x40);
        }
        return codes;
    }
}
