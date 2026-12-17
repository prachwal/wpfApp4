using System.IO;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Machines.Apple2;
using WpfApp4.Modules.Apple2.Services;

namespace WpfApp4.Modules.Apple2.Tests;

public sealed class Apple2RealFirmwareTests
{
    [Apple2FixtureFact("apple2.rom", "disk2_13_p5_341-0009.bin", "disk2_13_p6_341-0010.bin")]
    public void DiskIiBootsThirteenSectorDiskWithRealProms() => BootDisk(13, "disk2_13_p5_341-0009.bin", "disk2_13_p6_341-0010.bin");

    [Apple2FixtureFact("apple2.rom", "disk2_16_p5_341-0027.bin", "disk2_16_p6_341-0028.bin")]
    public void DiskIiBootsSixteenSectorDiskWithRealProms() => BootDisk(16, "disk2_16_p5_341-0027.bin", "disk2_16_p6_341-0028.bin");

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

    [Apple2FixtureFact("apple2plus.rom", "super_serial_341-0065-A.bin")]
    public void InTwoReceivesInputThroughRealSerialProm()
    {
        Apple2Machine machine = CreatePlus();
        SerialHostEndpoint endpoint = new();
        Apple2SuperSerialCard serial = new(endpoint, File.ReadAllBytes(Fixture("super_serial_341-0065-A.bin")));
        machine.Bus.Expansions.Insert(2, serial);
        // Set the ACIA to 9600 baud with DTR asserted before selecting the input slot.
        Type(machine, "POKE 49323,30:POKE 49322,11:IN#2\r");
        machine.Machine.Run(200_000, CancellationToken.None);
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

    private static void Type(Apple2Machine machine, string text)
    {
        foreach (char character in text)
        {
            machine.Bus.SendKey((byte)character);
            for (int step = 0; step < 100_000 && machine.Bus.KeyboardStrobe; step++) machine.Machine.RunInstruction();
            Assert.False(machine.Bus.KeyboardStrobe);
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
