using System.Text;

namespace WpfApp4.Emu.Machines.CoCo.Tests;

public sealed class CoCoCassetteRomTests
{
    [Theory]
    [InlineData(CoCoMachine.CoCoProfile)]
    [InlineData(CoCoMachine.Dragon32Profile)]
    public void NamedBinaryCassetteLoadsAndExecutesWithSystemRom(string profile)
    {
        string romDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "roms", "coco"));
        string basic = Path.Combine(romDir, "bas13.rom");
        string extended = Path.Combine(romDir, "extbas11.rom");
        string dragon = Path.Combine(romDir, "d32.rom");
        if (profile == CoCoMachine.CoCoProfile ? !File.Exists(basic) || !File.Exists(extended) : !File.Exists(dragon))
        {
            return;
        }

        byte[] rom = new byte[CoCoBus.SystemRomSize];
        if (profile == CoCoMachine.CoCoProfile)
        {
            File.ReadAllBytes(extended).CopyTo(rom, 0);
            File.ReadAllBytes(basic).CopyTo(rom, 0x2000);
        }
        else
        {
            File.ReadAllBytes(dragon).CopyTo(rom, 0);
        }

        List<byte> cassette = [];
        AddLeader(cassette);
        List<byte> header = [.. Encoding.ASCII.GetBytes("CASPROBE"), 2, 0, 0, 0x20, 0, 0x20, 0];
        AddBlock(cassette, 0, header);
        AddLeader(cassette);
        byte[] program = [0x86, 0x42, 0xB7, 0x06, 0x00, 0x39];
        AddBlock(cassette, 1, program);
        AddBlock(cassette, 0xFF, []);

        CoCoMachine machine = CoCoMachine.Create(profile, systemRom: rom);
        for (int i = 0; i < 120; i++)
        {
            machine.StepFrame();
        }

        machine.Bus.Cassette.Load(cassette.ToArray());
        Assert.True(machine.Bus.EnqueueText("CLOADM\"CASPROBE\"\r"));
        for (int i = 0; i < 1200 && machine.Bus.Read(0x2005) != 0x39; i++)
        {
            machine.StepFrame();
        }

        for (int i = 0; i < program.Length; i++)
        {
            Assert.Equal(program[i], machine.Bus.Read((ushort)(0x2000 + i)));
        }

        for (int i = 0; i < 100; i++)
        {
            machine.StepFrame();
        }

        Assert.False(machine.Bus.CassetteMotorOn);
        Assert.True(machine.Bus.EnqueueText("EXEC\r"));
        for (int i = 0; i < 100; i++)
        {
            machine.StepFrame();
        }

        Assert.Equal(0x42, machine.Bus.Read(0x0600));
    }

    private static void AddLeader(List<byte> cassette) => cassette.AddRange(Enumerable.Repeat((byte)0x55, 512));

    private static void AddBlock(List<byte> cassette, byte type, IReadOnlyCollection<byte> data)
    {
        cassette.AddRange([0x55, 0x3C, type, (byte)data.Count]);
        cassette.AddRange(data);
        cassette.Add((byte)((type + data.Count + data.Sum(b => b)) & 0xFF));
        cassette.Add(0x55);
    }
}
