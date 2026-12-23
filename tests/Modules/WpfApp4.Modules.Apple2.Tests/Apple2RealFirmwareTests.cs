using System.IO;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Machines.Apple2;
using WpfApp4.Modules.Apple2.Services;

namespace WpfApp4.Modules.Apple2.Tests;

public sealed class Apple2RealFirmwareTests
{
    [Apple2FixtureFact("apple2plus.rom")]
    public void NtscDiagnosticProducesTheExpectedHgrPattern()
    {
        Apple2Machine machine = CreatePlus();
        string listing = string.Join("\r", File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "NTSC-PATTERN.bas")));
        Type(machine, listing + "\rRUN\r", 20_000_000);
        const ushort lastAddress = 8192 + 7 * 1024 + 7 * 128 + 2 * 40 + 39;
        for (int batch = 0; batch < 40 && machine.Bus.Peek(lastAddress) != 0x81; batch++)
            machine.Machine.Run(25_000_000, CancellationToken.None);
        for (int y = 0; y < 192; y++)
        for (int x = 0; x < 40; x++)
        {
            int address = 8192 + (y & 7) * 1024 + ((y >> 3) & 7) * 128 + (y >> 6) * 40 + x;
            int expected = (y / 24) switch
            {
                0 => 0, 1 => 0x7F, 2 => 0x55, 3 => 0x2A, 4 => 0xD5, 5 => 0xAA,
                6 => x < 20 ? 0x55 : 0x2A, _ => (x & 1) == 0 ? 0x40 : 0x81
            };
            Assert.Equal((byte)expected, machine.Bus.Peek((ushort)address));
        }
    }

    [Apple2FixtureFact("apple2.rom", "disk2_13_p5_341-0009.bin", "disk2_13_p6_341-0010.bin")]
    public void DiskIiBootsThirteenSectorDiskWithRealProms() => BootDisk(13, "disk2_13_p5_341-0009.bin", "disk2_13_p6_341-0010.bin");

    [Apple2FixtureFact("apple2.rom", "disk2_16_p5_341-0027.bin", "disk2_16_p6_341-0028.bin")]
    public void DiskIiBootsSixteenSectorDiskWithRealProms() => BootDisk(16, "disk2_16_p5_341-0027.bin", "disk2_16_p6_341-0028.bin");

    [Apple2FixtureFact("apple2plus.rom", "disk2_16_p5_341-0027.bin", "disk2_16_p6_341-0028.bin", "dos33_system_master.dsk")]
    public void Dos33BootsAndSavesAndLoadsAProgramFromTheWrittenImage()
    {
        string directory = Directory.CreateTempSubdirectory("apple2-dos-").FullName;
        try
        {
            string path = Path.Combine(directory, "dos33.dsk");
            File.Copy(Fixture("dos33_system_master.dsk"), path);
            byte[] original = File.ReadAllBytes(path);
            Apple2Disk2Card card = new(File.ReadAllBytes(Fixture("disk2_16_p5_341-0027.bin")),
                File.ReadAllBytes(Fixture("disk2_16_p6_341-0028.bin")));
            Apple2ExpansionBus slots = new();
            slots.Insert(0, new Apple2LanguageCard());
            slots.Insert(6, card);
            byte[] rom = File.ReadAllBytes(Fixture("apple2plus.rom"));
            Apple2Machine machine = Apple2Machine.Create(rom[4096..], slots, extendedRom: rom[..4096]);
            Apple2Disk2Media media = Apple2Disk2Media.Open(path);
            media.InsertInto(card, 0);

            // Enter the Disk II bootstrap from the monitor, as with 6.
            byte[] trampoline = [0x20, 0x00, 0xC6, 0x4C, 0x03, 0x03];
            for (int i = 0; i < trampoline.Length; i++) machine.Bus.Write((uint)(0x300 + i), trampoline[i]);
            ((Cpu6502)machine.Machine.Cpu).SetRegister("PC", 0x300);
            machine.Machine.Run(200_000_000, CancellationToken.None);
            Assert.Contains("DOS VERSION 3.3", TextScreen(machine));

            Type(machine, "10 PRINT \"HELLO APPLE\"\r");
            machine.Machine.Run(30_000_000, CancellationToken.None);
            byte[] program = Enumerable.Range(0x801, 64).Select(address => machine.Bus.Peek((ushort)address)).ToArray();
            Type(machine, "SAVE TESTBOOT\r");
            machine.Machine.Run(150_000_000, CancellationToken.None);
            Assert.True(media.SaveFrom(card, 0));
            Assert.False(original.AsSpan().SequenceEqual(File.ReadAllBytes(path)));

            // Re-encode the persisted image so LOAD also checks the host writeback.
            Apple2Disk2Media.Open(path).InsertInto(card, 0);
            Type(machine, "NEW\r");
            machine.Machine.Run(30_000_000, CancellationToken.None);
            Type(machine, "LOAD TESTBOOT\r");
            machine.Machine.Run(60_000_000, CancellationToken.None);
            byte[] loaded = Enumerable.Range(0x801, 64).Select(address => machine.Bus.Peek((ushort)address)).ToArray();
            Assert.Equal(program, loaded);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private static string TextScreen(Apple2Machine machine)
    {
        char[] text = new char[24 * 41];
        for (int row = 0; row < 24; row++)
        {
            for (int col = 0; col < 40; col++)
            {
                int value = machine.Bus.Peek((ushort)(0x400 + ((row & 7) << 7) + (row >> 3) * 40 + col)) & 0x7F;
                text[row * 41 + col] = value is >= 32 and < 127 ? (char)value : ' ';
            }
            text[row * 41 + 40] = '\n';
        }
        return new string(text);
    }

    private static void BootDisk(int sectors, string p5, string p6)
    {
        string directory = Directory.CreateTempSubdirectory("apple2-boot-").FullName;
        try
        {
            byte[] disk = new byte[35 * sectors * 256];
            // Synthetic boot sector writes $5A to $0300 and loops.
            byte[] boot = [1, 0xA9, 0x5A, 0x8D, 0x00, 0x03, 0x4C, 0x06, 0x08];
            if (sectors == 13)
            {
                boot[0] = 0x99; // The 13-sector P5 compares the first byte with $99.
                boot[8] = 0x03;
            }
            boot.CopyTo(disk, 0);
            string path = Path.Combine(directory, sectors == 13 ? "boot.d13" : "boot.dsk");
            File.WriteAllBytes(path, disk);
            using Apple2EmulatorSession session = new();
            Assert.True(session.ConfigureFirmware(new(MainRomPath: Fixture("apple2.rom"))));
            Assert.True(session.ConfigureDisk2Firmware(Fixture(p5), Fixture(p6)));
            session.InsertDisk(path, writable: false);
            Step(session, 300);
            Assert.Equal(0x5A, session.ReadMemory(0x0300, 1)[0]);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Apple2FixtureFact("apple2plus.rom", "parallel_centronics.bin")]
    public void PrOneRoutesOutputThroughRealParallelPrinterProm()
    {
        Apple2Machine machine = CreatePlus();
        List<byte> printed = [];
        machine.Bus.Expansions.Insert(1, new Apple2ParallelPrinterCard(printed.Add, File.ReadAllBytes(Fixture("parallel_centronics.bin"))));
        Type(machine, "PR#1\rPRINT \"A\"\r");
        machine.Machine.Run(500_000, CancellationToken.None);
        Assert.Contains((byte)'A', printed.Select(value => (byte)(value & 0x7F)));
    }

    [SilentypeFixtureFact]
    public void SilentypeCalibrationListingPrintsThroughRealFirmware()
    {
        Apple2Machine machine = CreatePlus();
        const string silentype = "Apple Silentype Printer Interface Card ROM - 341-0039-00.bin";
        Apple2SilentypeCard card = new(File.ReadAllBytes(Path.Combine(FindFixtures(silentype)!, silentype)));
        machine.Bus.Expansions.Insert(1, card);
        string listing = string.Join("\r", File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "SILENTYPE-PATTERN.bas")));
        Type(machine, listing + "\rPR#1\rRUN\r", 20_000_000);
        machine.Machine.Run(100_000_000, CancellationToken.None);
        byte[] page = Assert.Single(card.CaptureState().Pages);
        Assert.True(page.Count(pixel => pixel != 0) > 1000);
    }

    [SilentypeFixtureFact]
    public void PrOnePrintsThroughRealSilentypeFirmware()
    {
        Apple2Machine machine = CreatePlus();
        const string silentype = "Apple Silentype Printer Interface Card ROM - 341-0039-00.bin";
        Apple2SilentypeCard card = new(File.ReadAllBytes(Path.Combine(FindFixtures(silentype)!, silentype)));
        machine.Bus.Expansions.Insert(1, card);
        Type(machine, "PR#1\rPRINT \"HELLO\"\r", 20_000_000);
        machine.Machine.Run(5_000_000, CancellationToken.None);
        Assert.Single(card.RenderPrintout());
        Assert.True(card.CaptureState().Pages[0].Count(pixel => pixel != 0) > 20);
    }


    [Apple2FixtureFact("apple2plus.rom", "super_serial_341-0065-A.bin")]
    public void PrTwoSendsOutputThroughRealSerialProm()
    {
        Apple2Machine machine = CreatePlus();
        SerialHostEndpoint endpoint = new();
        List<byte> output = [];
        endpoint.OutputByte += output.Add;
        Apple2SuperSerialCard serial = new(endpoint, File.ReadAllBytes(Fixture("super_serial_341-0065-A.bin")));
        // The SSC transmit routine waits for CTS, DSR and DCD from the attached device.
        serial.Acia.SetDeviceLines(new SerialDeviceLines(true, true, true, false));
        machine.Bus.Expansions.Insert(2, serial);

        Type(machine, "PR#2\r");
        machine.Machine.Run(2_000_000, CancellationToken.None);
        Type(machine, "PRINT \"HELLO\"\r");
        output.Clear();
        machine.Machine.Run(2_000_000, CancellationToken.None);
        string text = new(output.Select(value => (char)(value & 0x7F)).ToArray());
        Assert.Contains("HELLO", text, StringComparison.Ordinal);
    }

    [Apple2FixtureFact("apple2plus.rom", "super_serial_341-0065-A.bin")]
    public void InTwoReceivesInputThroughRealSerialProm()
    {
        Apple2Machine machine = CreatePlus();
        SerialHostEndpoint endpoint = new();
        Apple2SuperSerialCard serial = new(endpoint, File.ReadAllBytes(Fixture("super_serial_341-0065-A.bin")));
        machine.Bus.Expansions.Insert(2, serial);
        Type(machine, "IN#2\r");
        machine.Machine.Run(200_000, CancellationToken.None);
        Assert.Equal(0x1E, (int)serial.Acia.Control);
        Assert.Equal(0x0B, (int)serial.Acia.Peek(2));
        foreach (byte value in "POKE 768,65\r"u8)
        {
            Assert.True(endpoint.TryEnqueueInput(value));
            machine.Machine.Run(30_000, CancellationToken.None);
        }
        machine.Machine.Run(2_000_000, CancellationToken.None);
        Assert.Equal(65, machine.Bus.Peek(0x0300));
    }

    private static void Step(Apple2EmulatorSession session, int frames)
    {
        for (int frame = 0; frame < frames; frame++) session.StepFrame();
    }

    private static Apple2Machine CreatePlus()
    {
        byte[] rom = File.ReadAllBytes(Fixture("apple2plus.rom"));
        Apple2Machine machine = Apple2Machine.Create(rom[4096..], extendedRom: rom[..4096]);
        machine.Machine.Run(1_000_000, CancellationToken.None);
        return machine;
    }

    private static void Type(Apple2Machine machine, string text, int maxSteps = 100_000)
    {
        foreach (char character in text)
        {
            machine.Bus.SendKey((byte)character);
            for (int step = 0; step < maxSteps && machine.Bus.KeyboardStrobe; step++) machine.Machine.RunInstruction();
            Assert.True(!machine.Bus.KeyboardStrobe, $"Keyboard stalled at '{character}' PC=${machine.Machine.Cpu.ProgramCounter:X4}");
        }
    }

    private static string Fixture(string file) => Path.Combine(FindFixtures(file)!, file);

    internal static string? FindFixtures(params string[] files)
    {
        List<string> candidates = [];
        if (Environment.GetEnvironmentVariable("WPFAPP4_APPLE2_ROM_DIR") is { Length: > 0 } configured) candidates.Add(configured);
        for (DirectoryInfo? parent = new(AppContext.BaseDirectory); parent is not null; parent = parent.Parent)
            candidates.Add(Path.Combine(parent.FullName, "roms", "apple2"));
        candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"));
        return candidates.FirstOrDefault(directory => files.All(file => File.Exists(Path.Combine(directory, file))));
    }
}

internal sealed class Apple2FixtureFactAttribute : FactAttribute
{
    public Apple2FixtureFactAttribute(params string[] files)
    {
        if (Apple2RealFirmwareTests.FindFixtures(files) is null)
            Skip = "Local Apple II ROM fixture set is unavailable.";
    }
}

internal sealed class SilentypeFixtureFactAttribute : FactAttribute
{
    public SilentypeFixtureFactAttribute()
    {
        if (Apple2RealFirmwareTests.FindFixtures("apple2plus.rom") is null ||
            Apple2RealFirmwareTests.FindFixtures("Apple Silentype Printer Interface Card ROM - 341-0039-00.bin") is null)
            Skip = "Local Apple II Plus and Silentype ROMs are unavailable.";
    }
}
