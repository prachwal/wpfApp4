using System.IO;
using System.Linq;
using System.Reflection;
using WpfApp4.Configuration;
using WpfApp4.Emu.Machines.Apple2;
using WpfApp4.Modules.Apple2;
using WpfApp4.Modules.Apple2.Services;

namespace WpfApp4.Modules.Apple2.Tests;

public sealed class Apple2FirmwareTests
{
    private static readonly string[] PageFileNames = ["e000.rom", "e800.rom", "f000.rom", "f800.rom"];
    private static readonly byte[] ExpectedPageValues = [0x10, 0x11, 0x12, 0x13];

    [Fact]
    public void FullRomAndProgrammerAidSurvivePowerCycle()
    {
        string directory = CreateTempDirectory();
        try
        {
            string mainPath = Path.Combine(directory, "main.rom");
            string aidPath = Path.Combine(directory, "aid.rom");
            File.WriteAllBytes(mainPath, Filled(Apple2Machine.RomLength, 0x42));
            File.WriteAllBytes(aidPath, Filled(Apple2Bus.ProgrammerAidRomLength, 0x24));
            using Apple2EmulatorSession session = new();

            Assert.True(session.ConfigureFirmware(new(MainRomPath: mainPath, ExtensionRomPath: aidPath)));
            Assert.Equal(0x42, session.ReadMemory(0xE000, 1)[0]);
            Assert.Equal(0x24, session.ReadMemory(0xD000, 1)[0]);
            Assert.Equal("main.rom", session.FirmwareStatus.MainFirmware);
            Assert.Equal("aid.rom", session.FirmwareStatus.ExtensionFirmware);

            session.PowerCycle();
            Assert.Equal(0x42, session.ReadMemory(0xE000, 1)[0]);
            Assert.Equal(0x24, session.ReadMemory(0xD000, 1)[0]);

            byte[] state = session.SaveState();
            session.Reset();
            session.LoadState(state);
            Assert.Equal(0x42, session.ReadMemory(0xE000, 1)[0]);
            Assert.Equal(0x24, session.ReadMemory(0xD000, 1)[0]);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void FourPagesAreAssembledInAddressOrderAndBadSizesAreRejected()
    {
        string directory = CreateTempDirectory();
        try
        {
            string[] paths = PageFileNames.Select(name => Path.Combine(directory, name)).ToArray();
            for (int page = 0; page < paths.Length; page++) File.WriteAllBytes(paths[page], Filled(2 * 1024, (byte)(0x10 + page)));
            string badPath = Path.Combine(directory, "bad.rom");
            File.WriteAllBytes(badPath, Filled(1, 0xFF));

            using Apple2EmulatorSession session = new();
            MachineFirmwareSetting pages = new(Page0Path: paths[0], Page1Path: paths[1], Page2Path: paths[2], Page3Path: paths[3]);
            Assert.True(session.ConfigureFirmware(pages));
            Assert.Equal(ExpectedPageValues, Enumerable.Range(0, 4)
                .Select(index => session.ReadMemory((uint)(0xE000 + index * 0x800), 1)[0]).ToArray());
            Assert.Equal(paths[0], session.FirmwareStatus.Pages["E000"]);
            Assert.False(session.ConfigureFirmware(new(MainRomPath: badPath)));
            Assert.False(session.ConfigureFirmware(new(ExtensionRomPath: badPath)));
            Assert.Contains("2 KiB", session.FirmwareStatus.Error, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Disk2RejectsAnUnmatchedOrIncompletePromPair()
    {
        string directory = CreateTempDirectory();
        try
        {
            string p5Path = Path.Combine(directory, "p5.bin");
            string p6Path = Path.Combine(directory, "p6.bin");
            File.WriteAllBytes(p5Path, Filled(Apple2Disk2Card.PromSize, 0x5A));
            File.WriteAllBytes(p6Path, Filled(Apple2Disk2Card.PromSize, 0xA5));
            using Apple2EmulatorSession session = new();

            Assert.False(session.ConfigureDisk2Firmware(p5Path, null));
            Assert.Contains("Both Disk II", session.Disk2FirmwareStatus.Error, StringComparison.Ordinal);
            Assert.False(session.ConfigureDisk2Firmware(p5Path, p6Path));
            Assert.Contains("matching 13-sector or 16-sector", session.Disk2FirmwareStatus.Error, StringComparison.Ordinal);
            Assert.False(session.Disk2FirmwareStatus.Installed);
            Assert.True(session.ConfigureDisk2Firmware(null, null));
            Assert.Null(session.Disk2FirmwareStatus.Error);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void SilentypeUsesSeparateSlotOneCardAndSharedC800Rom()
    {
        string directory = CreateTempDirectory();
        try
        {
            string path = Path.Combine(directory, "silentype.rom");
            byte[] rom = Enumerable.Range(0, Apple2SilentypeCard.RomLength).Select(value => (byte)(value ^ 0xA5)).ToArray();
            File.WriteAllBytes(path, rom);
            using Apple2EmulatorSession session = new();

            Assert.False(session.SetSilentypeCard(true));
            Assert.True(Apple2FirmwareLoader.TryReadSilentypeRom(path, out byte[] loaded));
            Assert.True(session.ConfigureSilentypeRom(loaded));
            Assert.True(session.SetSilentypeCard(true));
            Apple2SilentypeCard card = (Apple2SilentypeCard)typeof(Apple2EmulatorSession)
                .GetField("_silentypeCard", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(session)!;
            for (int bit = 15; bit >= 0; bit--) card.WriteIo(1, (byte)(2 | ((0x0200 >> bit) & 1)));
            card.WriteIo(1, 0x10);
            card.Advance(400);
            card.WriteIo(1, 0);
            card.WriteIo(1, 0x10);
            Assert.Equal(1, card.PageCount);
            Assert.False(session.SetPrinter("fx80"));
            Assert.Null(session.PrinterStatus);
            Assert.Empty(session.RawPrintout());
            Assert.Empty(session.RenderPrintout());
            Assert.True(session.SetSilentypeCard(false));

            byte[] serialRom = Enumerable.Range(0, Apple2SuperSerialCard.RomLength).Select(value => (byte)(value ^ 0x5A)).ToArray();
            Assert.True(session.ConfigureSuperSerialRom(serialRom));
            Assert.True(session.SetSilentypeCard(true));
            Assert.True(session.SetSuperSerialCard(true));
            Assert.True(session.SetSuperSerialCard(false));
            Assert.True(session.SetSilentypeCard(false));

            Assert.True(session.SetPrinter("fx80"));
            Assert.False(session.SetSilentypeCard(true));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void CardRomChangesPreserveSelectedSlotsAndOtherCards()
    {
        using Apple2EmulatorSession session = new();
        Apple2Machine machine = (Apple2Machine)typeof(Apple2EmulatorSession)
            .GetField("_machine", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(session)!;
        byte[] serialRom = Filled(Apple2SuperSerialCard.RomLength, 0xA5);
        byte[] silentypeRom = Filled(Apple2SilentypeCard.RomLength, 0x5A);

        Assert.True(session.ConfigureSilentypeRom(silentypeRom));
        Assert.True(session.SetSlotCard(1, Apple2Expansions.MockingboardId));
        Assert.True(session.SetSlotCard(2, Apple2Expansions.JoyportId));
        Assert.True(session.SetSlotCard(4, Apple2Expansions.SuperSerialId));
        Assert.True(session.ConfigureSuperSerialRom(serialRom));
        Assert.Equal(Apple2Expansions.SuperSerialId, session.GetSlotCardId(4));
        Assert.Equal(Apple2Expansions.JoyportId, session.GetSlotCardId(2));
        Assert.Equal(0xA5, machine.Bus.Read(0xC400));
        Assert.True(session.ConfigureSuperSerialRom(null));
        Assert.Equal(Apple2Expansions.SuperSerialId, session.GetSlotCardId(4));
        Assert.Equal(Apple2Expansions.JoyportId, session.GetSlotCardId(2));

        Assert.True(session.SetSuperSerialCard(false));
        Assert.Null(session.GetSlotCardId(4));
        Assert.Equal(Apple2Expansions.JoyportId, session.GetSlotCardId(2));
        Assert.True(session.SetSlotCard(4, Apple2Expansions.SilentypeId));
        Assert.True(session.ConfigureSilentypeRom(silentypeRom));
        Assert.Equal(Apple2Expansions.SilentypeId, session.GetSlotCardId(4));
        Assert.Equal(Apple2Expansions.MockingboardId, session.GetSlotCardId(1));
        Assert.Equal(0x5A, machine.Bus.Read(0xC400));
        Assert.True(session.SetSilentypeCard(false));
        Assert.Equal(Apple2Expansions.MockingboardId, session.GetSlotCardId(1));
        Assert.True(session.SetSlotCard(4, Apple2Expansions.SilentypeId));
        Assert.True(session.ConfigureSilentypeRom(null));
        Assert.Null(session.GetSlotCardId(4));
        Assert.Equal(Apple2Expansions.MockingboardId, session.GetSlotCardId(1));

        Assert.True(session.SetSlotCard(4, Apple2Expansions.PrinterId));
        Assert.True(session.ConfigureParallelPrinterRom(Filled(Apple2ParallelPrinterCard.RomLength, 0xC3)));
        Assert.Equal(Apple2Expansions.PrinterId, session.GetSlotCardId(4));
        Assert.Equal(Apple2Expansions.MockingboardId, session.GetSlotCardId(1));
        Assert.Equal(0xC3, machine.Bus.Read(0xC400));
        Assert.True(session.ConfigureParallelPrinterRom(null));
        Assert.Equal(Apple2Expansions.PrinterId, session.GetSlotCardId(4));
        Assert.Equal(Apple2Expansions.MockingboardId, session.GetSlotCardId(1));
    }

    private static byte[] Filled(int count, byte value)
    {
        byte[] bytes = new byte[count];
        Array.Fill(bytes, value);
        return bytes;
    }

    private static string CreateTempDirectory()
    {
        string path = Path.Combine(Path.GetTempPath(), $"apple2-firmware-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }
}
