using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Devices.Nes;

namespace WpfApp4.Emu.Machines.Nes.Tests;

public sealed class NesBusTests
{
    /// <summary>A mapper whose reads would change state: Peek must take the side-effect-free path.</summary>
    private sealed class PeekMapper : INesMapper
    {
        public int ReadCount { get; private set; }

        public bool CpuRead(ushort address, out byte value)
        {
            ReadCount++;
            value = 0xEE;
            return true;
        }

        public bool CpuPeek(ushort address, out byte value)
        {
            value = 0x5A;
            return true;
        }

        public void CpuWrite(ushort address, byte value) { }

        public byte PpuRead(ushort address) => 0;

        public void PpuWrite(ushort address, byte value) { }

        public byte[]? BatteryRam => null;

        public byte[] CaptureState() => [];

        public void RestoreState(byte[] state) { }
    }

    [Fact]
    public void Peek_Uses_CpuPeek_Not_CpuRead()
    {
        var mapper = new PeekMapper();
        var bus = new NesBus(NesProfile.All[0], mapper);

        Assert.Equal(0x5A, bus.Peek(0x8000));
        Assert.Equal(0, mapper.ReadCount);
    }

    private static NesBus CreateBus(NesProfile profile, byte fill = 0)
    {
        var prg = new byte[16 * 1024];
        Array.Fill(prg, fill);
        var cartridge = new NesCartridge(0, 0, prg, [], 0, 0, 8 * 1024, 0, NesMirroring.Horizontal, false, false, 0, 0);
        return new NesBus(profile, NesMapperFactory.Create(cartridge));
    }

    [Fact]
    public void Ram_Mirrors_Every_0800()
    {
        var bus = CreateBus(NesProfile.All[0]);

        bus.Write(0x0000, 0x5A);

        Assert.Equal(0x5A, bus.Read(0x0800));
        Assert.Equal(0x5A, bus.Read(0x1000));
        Assert.Equal(0x5A, bus.Read(0x1800));
    }

    [Fact]
    public void Read_Unmapped_4020_Returns_Last_Bus_Value()
    {
        var bus = CreateBus(NesProfile.All[0]);
        bus.Ram[0x10] = 0xA7;
        bus.Read(0x0010);

        // NROM drives nothing at $4020; neither does a PRG-RAM-less $6000.
        Assert.Equal(0xA7, bus.Read(0x4020));
        Assert.Equal(0xA7, bus.Read(0x6000));
    }

    [Fact]
    public void Read_4015_Does_Not_Update_OpenBus()
    {
        var bus = CreateBus(NesProfile.All[0]);
        bus.Ram[0] = 0x55;
        bus.Read(0x0000);

        // The placeholder APU answers 0, so an updated latch would read back 0.
        bus.Read(0x4015);

        Assert.Equal(0x55, bus.OpenBus);
        Assert.Equal(0x55, bus.Read(0x4020));
    }

    [Fact]
    public void Read_4015_Bit5_Is_Open_Bus_Without_Refreshing_It()
    {
        var bus = CreateBus(NesProfile.All[0]);
        bus.Ram[0] = 0x20;
        bus.Read(0x0000);

        Assert.Equal(0x20, bus.Read(0x4015));
        Assert.Equal(0x20, bus.OpenBus);
    }

    [Fact]
    public void Write_4015_And_Read_Back_Length_Status_Through_The_Bus()
    {
        var bus = CreateBus(NesProfile.All[0]);
        bus.Write(0x4015, 0x01);
        bus.Write(0x4003, 0x08);
        bus.Ram[0] = 0x00;
        bus.Read(0x0000);

        Assert.Equal(0x01, bus.Read(0x4015));
    }

    [Theory]
    [InlineData("nes-ntsc", 12)]
    [InlineData("nes-pal", 16)]
    public void Cpu_Cycle_Costs_12_Master_Clocks_Ntsc_And_16_Pal(string profileId, int clocksPerCycle)
    {
        var profile = NesProfile.All.Single(p => p.Id == profileId);
        var bus = CreateBus(profile, fill: 0xEA); // NOP everywhere
        var cpu = new Cpu6502(bus, Cpu6502Variant.Ricoh2A03);
        bus.Cpu = cpu;
        long before = bus.MasterClock; // the reset vector reads already ran

        var result = cpu.Step();

        Assert.Equal(2, result.Cycles);
        Assert.Equal(before + (2 * clocksPerCycle), bus.MasterClock);
        Assert.Equal(bus.MasterClock, bus.Ppu.Clock);
        Assert.Equal(bus.MasterClock, bus.Apu.Clock);
    }

    [Fact]
    public void Read_Phase_Is_Earlier_Than_Write_Phase()
    {
        foreach (var profile in NesProfile.All)
        {
            var timing = profile.Timing;
            var readBus = CreateBus(profile);
            var writeBus = CreateBus(profile);

            readBus.Read(0x2002);
            long readAt = readBus.Ppu.AccessClock;
            writeBus.Write(0x2000, 0);
            long writeAt = writeBus.Ppu.AccessClock;

            Assert.Equal(timing.ReadPhase, readAt);
            Assert.Equal(timing.WritePhase, writeAt);
            Assert.True(readAt < writeAt);
        }
    }

    [Fact]
    public void Read_4016_Upper_Bits_Come_From_Open_Bus_0x40()
    {
        var bus = CreateBus(NesProfile.All[0]);
        bus.Ram[0] = 0x40;
        bus.Read(0x0000); // leaves $40 on the data bus

        // Pad 1 with nothing pressed: bit 0 = 0, bits 1-4 = 0, bits 5-7 from open bus ($40).
        Assert.Equal(0x40, bus.Read(0x4016));
        Assert.Equal(0x40, bus.OpenBus);
    }

    [Fact]
    public void Write_4016_Bit0_Strobes_Both_Pads()
    {
        var bus = CreateBus(NesProfile.All[0]);
        bus.Pads[0].Buttons = 0x01; // A on pad 1
        bus.Pads[1].Buttons = 0x02; // B on pad 2
        bus.Write(0x4016, 0); // CPU cycle 1: retain the low output
        bus.Read(0x0000); // CPU cycle 2: align the following high write to the sampled phase
        bus.Write(0x4016, 1);
        bus.Read(0x0000); // sample high
        bus.Write(0x4016, 0);
        bus.Read(0x0000); // sample low and latch the buttons

        Assert.Equal(1, bus.Read(0x4016) & 1); // pad 1: A
        Assert.Equal(0, bus.Read(0x4016) & 1); // pad 1: B is up
        Assert.Equal(0, bus.Read(0x4017) & 1); // pad 2: A is up
        Assert.Equal(1, bus.Read(0x4017) & 1); // pad 2: B
    }

    [Fact]
    public void Write_4016_One_Cycle_Strobe_On_Get_Cycle_Is_Missed()
    {
        var bus = CreateBus(NesProfile.All[0]);
        bus.Pads[0].Buttons = 0x01; // A on pad 1
        bus.Read(0x0000); // align the one-cycle high pulse to the get->put transition
        bus.Write(0x4016, 0); // CPU cycle 1: establish the low output
        bus.Write(0x4016, 1); // CPU cycle 2: high is pending between sample phases
        bus.Write(0x4016, 0); // CPU cycle 3: low overwrites it before the output is sampled

        Assert.Equal(0, bus.Read(0x4016) & 1); // no falling edge reached the controller, so its zero latch remains
    }

    [Fact]
    public void Write_4016_Strobe_On_Get_Cycle_Is_Sampled_On_Next_Put_Unless_Overwritten()
    {
        var bus = CreateBus(NesProfile.All[0]);
        bus.Pads[0].Buttons = 0x03; // A and B on pad 1
        bus.Write(0x4016, 1); // CPU cycle 1: high output is pending
        bus.Read(0x0000); // CPU cycle 2: sample the still-high output
        bus.Write(0x4016, 0); // CPU cycle 3: low output is pending
        bus.Read(0x0000); // CPU cycle 4: sample the low output and latch buttons

        Assert.Equal(1, bus.Read(0x4016) & 1); // A
        Assert.Equal(1, bus.Read(0x4016) & 1); // B
    }

    private sealed class ExpansionAudioMapper(float sample) : INesMapper
    {
        public bool CpuRead(ushort address, out byte value) { value = 0; return false; }
        public void CpuWrite(ushort address, byte value) { }
        public byte PpuRead(ushort address) => 0;
        public void PpuWrite(ushort address, byte value) { }
        public float ExpansionAudio() => sample;
        public byte[]? BatteryRam => null;
        public byte[] CaptureState() => [];
        public void RestoreState(byte[] state) { }
    }

    [Fact]
    public void Apu_Output_Mixes_Mapper_ExpansionAudio()
    {
        var bus = new NesBus(NesProfile.All[0], new ExpansionAudioMapper(0.25f));
        Assert.Equal(0.25f, bus.Apu.Output(), precision: 5);
    }
}
