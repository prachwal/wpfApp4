using WpfApp4.Emu.Devices.Nes;
using WpfApp4.Emu.Cpu.Mos6502;

namespace WpfApp4.Emu.Machines.Nes.Tests;

/// <summary>
/// OAM DMA ($4014) and DMC DMA on the NES bus (nesdev wiki "DMA", "APU DMC", "Controller reading" / "DPCM glitch"). The CPU is not
/// involved: the tests issue the bus cycles themselves, one call per CPU cycle. A cycle is "even" or "odd" by the APU cycle
/// counter at the moment the cycle starts; get cycles (where DMA reads) are the even ones.
/// </summary>
public sealed class NesDmaTests
{
    private static NesBus CreateBus(NesProfile? profile = null, byte prgFill = 0)
    {
        var prg = new byte[16 * 1024];
        Array.Fill(prg, prgFill);
        var cartridge = new NesCartridge(0, 0, prg, [], 0, 0, 8 * 1024, 0, NesMirroring.Horizontal, false, false, 0, 0);
        return new NesBus(profile ?? NesProfile.All[0], NesMapperFactory.Create(cartridge));
    }

    private static void AlignTo(NesBus bus, int parity)
    {
        bus.Read(0x0000); // the first cycle after construction has not been ticked yet
        while ((bus.Apu.CycleCount & 1) != parity)
        {
            bus.Read(0x0000);
        }
    }

    private static void FillPage(NesBus bus, int page)
    {
        for (int i = 0; i < 256; i++)
        {
            bus.Ram[(page << 8 & 0x7FF) + i] = (byte)(i ^ 0x5A);
        }
    }

    /// <summary>Bus cycles the DMA took: the write of $4014 and then one read that gets halted.</summary>
    private static long OamDmaCycles(NesBus bus)
    {
        long before = bus.Dma.StolenCycles;
        bus.Write(0x4014, 0x02);
        bus.Read(0x0000); // the halted read
        return bus.Dma.StolenCycles - before;
    }

    [Fact]
    public void Oam_Dma_Takes_513_Cycles_Started_On_Even_Cycle()
    {
        var bus = CreateBus();
        AlignTo(bus, 0);

        Assert.Equal(513, OamDmaCycles(bus));
    }

    [Fact]
    public void Oam_Dma_Takes_514_Cycles_Started_On_Odd_Cycle()
    {
        var bus = CreateBus();
        AlignTo(bus, 1);

        Assert.Equal(514, OamDmaCycles(bus));
    }

    [Fact]
    public void Oam_Dma_Costs_Match_The_Master_Clock()
    {
        var bus = CreateBus();
        AlignTo(bus, 0);
        bus.Write(0x4014, 0x02);
        long clock = bus.MasterClock;

        bus.Read(0x0000);

        Assert.Equal(clock + ((513 + 1) * 12L), bus.MasterClock); // the stolen cycles plus the read itself
    }

    [Fact]
    public void Oam_Dma_Cycles_Are_Sampled_By_And_Added_To_The_Cpu()
    {
        var bus = CreateBus(prgFill: 0xEA);
        var cpu = new Cpu6502(bus, Cpu6502Variant.Ricoh2A03);
        bus.Cpu = cpu;
        cpu.SetRegister("PC", 0xC000);

        bus.Write(0x4014, 0x02);
        var step = cpu.Step();

        Assert.Equal(514, bus.Dma.StolenCycles);
        Assert.Equal(2 + bus.Dma.StolenCycles, step.Cycles); // two NOP cycles plus the stolen OAM DMA cycles
        Assert.Equal(step.Cycles, cpu.TotalCycles);
    }

    [Fact]
    public void Oam_Dma_Copies_256_Bytes_From_Page_To_Oam()
    {
        var bus = CreateBus();
        FillPage(bus, 2);
        bus.Write(0x2003, 0x00);

        bus.Write(0x4014, 0x02);
        bus.Read(0x0000);

        for (int i = 0; i < 256; i++)
        {
            Assert.Equal((byte)(i ^ 0x5A), bus.Ppu.Oam[i]);
        }
    }

    [Fact]
    public void Oam_Dma_Starts_At_Oamaddr_And_Wraps()
    {
        var bus = CreateBus();
        FillPage(bus, 2);
        bus.Write(0x2003, 0x10);

        bus.Write(0x4014, 0x02);
        bus.Read(0x0000);

        for (int i = 0; i < 256; i++)
        {
            Assert.Equal((byte)(i ^ 0x5A), bus.Ppu.Oam[(0x10 + i) & 0xFF]);
        }
    }

    [Fact]
    public void Oam_Dma_Waits_For_A_Read_Cycle()
    {
        var bus = CreateBus();
        bus.Write(0x4014, 0x02);
        long before = bus.Dma.StolenCycles;

        bus.Write(0x0000, 0x00); // a write is never halted
        bus.Write(0x0001, 0x00);

        Assert.Equal(before, bus.Dma.StolenCycles);
        bus.Read(0x0000);
        Assert.True(bus.Dma.StolenCycles - before >= 513);
    }

    [Fact]
    public void Oam_Dma_Uses_The_Last_Page_Written()
    {
        var bus = CreateBus();
        bus.Ram[0x200] = 0x11;
        bus.Ram[0x300 & 0x7FF] = 0x77; // page 3 mirrors into the 2 KiB of RAM
        bus.Write(0x2003, 0x00);

        bus.Write(0x4014, 0x02);
        bus.Write(0x4014, 0x03); // INC $4014: the second write wins
        bus.Read(0x0000);

        Assert.Equal(0x77, bus.Ppu.Oam[0]);
        Assert.Equal(1, bus.Dma.OamTransfers);
    }

    private static void StartDmc(NesBus bus, byte rate, byte lengthRegister, byte control = 0x00)
    {
        bus.Write(0x4010, (byte)(control | rate));
        bus.Write(0x4012, 0x00);
        bus.Write(0x4013, lengthRegister);
        bus.Write(0x4015, 0x10);
    }

    [Fact]
    public void Dmc_Dma_Steals_Four_Cycles_Typically()
    {
        var bus = CreateBus();
        StartDmc(bus, 0x0F, 0x04); // fastest rate, 65 bytes
        var costs = new List<long>();
        long last = 0;
        for (int i = 0; i < 4000 && costs.Count < 5; i++)
        {
            bus.Read(0x0000);
            if (bus.Dma.StolenCycles != last)
            {
                costs.Add(bus.Dma.StolenCycles - last);
                last = bus.Dma.StolenCycles;
            }
        }

        Assert.Equal(5, costs.Count);
        Assert.Equal(3, costs[0]); // the load DMA halts on a get cycle: halt, dummy, get
        for (int i = 1; i < costs.Count; i++)
        {
            Assert.Equal(4, costs[i]); // reloads halt on a put cycle: halt, dummy, alignment, get
        }
    }

    [Fact]
    public void Dmc_Dma_Waits_For_A_Read_Cycle_And_Reads_The_Sample()
    {
        var bus = CreateBus(prgFill: 0x00);
        StartDmc(bus, 0x0F, 0x00);
        for (int i = 0; i < 6; i++)
        {
            bus.Write(0x0000, 0x00); // writes through the whole request window
        }

        Assert.Equal(0, bus.Dma.StolenCycles);
        Assert.True(bus.Apu.DmcDmaPending);

        bus.Read(0x0000);

        Assert.False(bus.Apu.DmcDmaPending);
        Assert.Equal(1, bus.Dma.DmcFetches);
        Assert.False(bus.Apu.Dmc.BufferEmpty);
    }

    [Fact]
    public void Dmc_Dma_Fetches_From_The_Sample_Address()
    {
        var prg = new byte[16 * 1024];
        prg[0x0040] = 0xA5; // $4012 = 1: $C040, the 16 KiB image is mirrored at $C000
        var cartridge = new NesCartridge(0, 0, prg, [], 0, 0, 8 * 1024, 0, NesMirroring.Horizontal, false, false, 0, 0);
        var bus = new NesBus(NesProfile.All[0], NesMapperFactory.Create(cartridge));
        bus.Write(0x4012, 0x01);
        bus.Write(0x4013, 0x01); // 17 bytes
        bus.Write(0x4015, 0x10);

        for (int i = 0; i < 10; i++)
        {
            bus.Read(0x0000);
        }

        Assert.Equal(1, bus.Dma.DmcFetches);
        Assert.Equal(0xA5, bus.Apu.Dmc.SampleBuffer);
        Assert.Equal(0xC041, bus.Apu.DmcDmaRequest.Address);
        Assert.Equal(16, bus.Apu.Dmc.BytesRemaining);
    }

    private static byte[] ReadPadBits(NesBus bus, int count)
    {
        var bits = new byte[count];
        for (int i = 0; i < count; i++)
        {
            bits[i] = (byte)(bus.Read(0x4016) & 1);
        }

        return bits;
    }

    [Fact]
    public void Dmc_Dma_Dummy_Read_Of_4016_Double_Clocks_Controller()
    {
        // All buttons released: eight 0 bits, then 1s. Seven reads leave one 0 for an undisturbed controller.
        var plain = CreateBus();
        plain.Write(0x4016, 1);
        plain.Write(0x4016, 0);
        ReadPadBits(plain, 7);
        Assert.Equal(0, plain.Read(0x4016) & 1);

        var bus = CreateBus();
        bus.Write(0x4016, 1);
        bus.Write(0x4016, 0);
        StartDmc(bus, 0x0F, 0x00); // the load DMA halts on the 3rd or 4th cycle after $4015, in the middle of the reads
        ReadPadBits(bus, 7);

        Assert.Equal(1, bus.Dma.DmcFetches);
        Assert.Equal(1, bus.Read(0x4016) & 1); // the halted read clocked the pad once more: the 8th bit is gone
    }

    [Fact]
    public void Dmc_Dma_Dummy_Reads_Of_4016_Do_Not_Repeat_During_The_Whole_Stall()
    {
        // Only the halted read and the real read clock the pad, not the dummy and alignment cycles in between (hardware: the
        // address stays selected, there is one clock per contiguous read; blargg dma_4016_read prints 08 08 07 08 08).
        var bus = CreateBus();
        bus.Write(0x4016, 1);
        bus.Write(0x4016, 0);
        StartDmc(bus, 0x0F, 0x00);
        ReadPadBits(bus, 6);

        // After six reads plus exactly one extra clock the pad has given 7 bits: two more reads return 0 then 1.
        Assert.Equal(0, bus.Read(0x4016) & 1);
        Assert.Equal(1, bus.Read(0x4016) & 1);
    }

    [Fact]
    public void Dmc_Dma_Dummy_Reads_Of_2007_Advance_The_Address_For_Every_Stolen_Read_Cycle()
    {
        var bus = CreateBus();
        bus.Write(0x2006, 0x00);
        bus.Write(0x2006, 0x00);
        StartDmc(bus, 0x0F, 0x00);
        int before = bus.Ppu.VramAddress;

        for (int i = 0; i < 7; i++)
        {
            bus.Read(0x2007);
        }

        // The load DMA is 3 cycles: halt and dummy read the register again, the get cycle reads the sample: 2 extra reads.
        Assert.Equal(1, bus.Dma.DmcFetches);
        Assert.Equal(before + 7 + 2, bus.Ppu.VramAddress);
    }

    /// <summary>
    /// A reload DMA that falls inside an OAM DMA does not cost its usual 4 cycles: nesdev "DMA" gives 2 in the common case (the DMC
    /// get, then one alignment cycle for the OAM read), 1 when it lands on the second-to-last OAM put and 3 on the last one.
    /// The start of the OAM DMA is swept over the 520 cycles before the next reload (slowest rate: one fetch per 3424 cycles).
    /// </summary>
    [Fact]
    public void Dmc_Dma_During_Oam_Dma_Costs_Extra_Cycles()
    {
        var extras = new Dictionary<long, int>();
        for (int gap = 2900; gap <= 3430; gap++)
        {
            var bus = CreateBus();
            StartDmc(bus, 0x00, 0x10); // slowest rate, 257 bytes
            while (bus.Dma.DmcFetches < 2)
            {
                bus.Read(0x0000); // the load and the first reload
            }

            for (int i = 0; i < gap; i++)
            {
                bus.Read(0x0000);
            }

            long stolen = bus.Dma.StolenCycles;
            long fetches = bus.Dma.DmcFetches;
            long parity = bus.Apu.CycleCount & 1;
            bus.Write(0x4014, 0x02);
            bus.Read(0x0000);
            if (bus.Dma.DmcFetches - fetches != 1)
            {
                continue;
            }

            long oamOnly = parity == 0 ? 513 : 514; // started on an even cycle: 513
            long extra = bus.Dma.StolenCycles - stolen - oamOnly;
            extras[extra] = extras.GetValueOrDefault(extra) + 1;
        }

        Assert.True(extras.Count > 0, "no OAM DMA contained a DMC fetch");
        Assert.All(extras.Keys, e => Assert.InRange(e, 1, 3));
        Assert.True(extras.GetValueOrDefault(2) > extras.GetValueOrDefault(1) + extras.GetValueOrDefault(3), string.Join(", ", extras));
        Assert.True(extras.ContainsKey(1) && extras.ContainsKey(3), "the edge cases at the end of the OAM DMA: " + string.Join(", ", extras));
    }
}
