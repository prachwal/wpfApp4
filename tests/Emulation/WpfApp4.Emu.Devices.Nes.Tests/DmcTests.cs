using WpfApp4.Emu.Devices.Nes;

namespace WpfApp4.Emu.Devices.Nes.Tests;

/// <summary>
/// The DMC of the 2A03: rate table, 7-bit output level, loop, interrupt, buffer and the DMA request it raises (nesdev wiki "APU DMC",
/// "DMA"). The APU is driven one CPU cycle at a time; the machine's DMA is replaced by <see cref="Apu2A03.CompleteDmcDma"/>.
/// </summary>
public sealed class DmcTests
{
    private static readonly int[] NtscRates = [428, 380, 340, 320, 286, 254, 226, 214, 190, 160, 142, 128, 106, 84, 72, 54];
    private static readonly int[] PalRates = [398, 354, 316, 298, 276, 236, 210, 198, 176, 148, 132, 118, 98, 78, 66, 50];

    private static Apu2A03 Create(NesRegionTiming? timing = null) =>
        new(timing ?? NesRegionTiming.Ntsc, NesMapperFactory.Create(
            new NesCartridge(0, 0, new byte[16 * 1024], [], 0, 0, 8 * 1024, 0, NesMirroring.Horizontal, false, false, 0, 0)));

    private static int RunUntilDma(Apu2A03 apu, int limit = 3000)
    {
        for (int i = 1; i <= limit; i++)
        {
            apu.ClockCpuCycle();
            if (apu.DmcDmaPending)
            {
                return i;
            }
        }

        Assert.Fail("no DMC DMA request");
        return -1;
    }

    private static void Cycles(Apu2A03 apu, int count)
    {
        for (int i = 0; i < count; i++)
        {
            apu.ClockCpuCycle();
        }
    }

    /// <summary>Starts a one-byte sample ($4012 = 0, $4013 = 0) at rate index <paramref name="rate"/> and delivers its byte.</summary>
    private static Apu2A03 PlayByte(byte control, byte value, int level = 0)
    {
        var apu = Create();
        apu.WriteRegister(0x4010, (byte)(control | 15)); // fastest rate: 54 cycles per bit
        apu.WriteRegister(0x4011, (byte)level);
        apu.WriteRegister(0x4013, 0);
        apu.WriteRegister(0x4015, 0x10);
        RunUntilDma(apu);
        apu.CompleteDmcDma(value);
        return apu;
    }

    [Fact]
    public void Rate_Table_Ntsc_Matches_Nesdev()
    {
        Assert.Equal(NtscRates, ApuTables.DmcRatesNtsc.Select(r => (int)r));
        for (int index = 0; index < 16; index++)
        {
            var apu = Create();
            apu.WriteRegister(0x4010, (byte)index);
            Assert.Equal(NtscRates[index], apu.Dmc.Period);
        }
    }

    [Fact]
    public void Rate_Table_Pal_Matches_Nesdev()
    {
        Assert.Equal(PalRates, ApuTables.DmcRatesPal.Select(r => (int)r));
        var apu = Create(NesRegionTiming.Pal);
        apu.WriteRegister(0x4010, 0x0F);
        Assert.Equal(50, apu.Dmc.Period);
    }

    [Fact]
    public void Output_Level_Is_Clocked_Once_Per_Rate_Period()
    {
        var apu = PlayByte(0x00, 0xFF, level: 10);
        int start = apu.Dmc.Level;
        int changes = 0;
        int last = start;
        for (int i = 0; i < 54 * 30; i++)
        {
            apu.ClockCpuCycle();
            if (apu.Dmc.Level != last)
            {
                changes++;
                last = apu.Dmc.Level;
            }
        }

        // The byte starts playing at the end of the current output cycle (up to 8 clocks), then each of its 8 ones adds 2.
        Assert.Equal(8, changes);
        Assert.Equal(start + (2 * changes), apu.Dmc.Level);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 7)]
    [InlineData(false, 15)]
    [InlineData(true, 0)]
    [InlineData(true, 9)]
    [InlineData(true, 15)]
    public void Output_Level_Changes_Exactly_One_Rate_Period_Apart(bool pal, int index)
    {
        // A byte of all ones: every output clock adds 2, so the gap between two level changes is the period from the rate table, in CPU cycles.
        var timing = pal ? NesRegionTiming.Pal : NesRegionTiming.Ntsc;
        var rates = pal ? PalRates : NtscRates;
        var apu = Create(timing);
        apu.WriteRegister(0x4010, (byte)index);
        apu.WriteRegister(0x4011, 10);
        apu.WriteRegister(0x4013, 0);
        apu.WriteRegister(0x4015, 0x10);
        RunUntilDma(apu);
        apu.CompleteDmcDma(0xFF);

        var changeCycles = new List<int>();
        int last = apu.Dmc.Level;
        for (int cycle = 0; cycle < rates[index] * 40 && changeCycles.Count < 8; cycle++)
        {
            apu.ClockCpuCycle();
            if (apu.Dmc.Level != last)
            {
                changeCycles.Add(cycle);
                last = apu.Dmc.Level;
            }
        }

        Assert.Equal(8, changeCycles.Count);
        for (int i = 1; i < changeCycles.Count; i++)
        {
            Assert.Equal(rates[index], changeCycles[i] - changeCycles[i - 1]);
        }
    }

    [Fact]
    public void Direct_Load_Sets_The_Level_While_Idle()
    {
        var apu = Create();
        apu.WriteRegister(0x4011, 0xFF);

        Assert.Equal(0x7F, apu.Dmc.Level);
        Assert.Equal(0, apu.Dmc.BytesRemaining);
    }

    [Fact]
    public void Output_Level_Saturates_At_0_And_127()
    {
        var up = PlayByte(0x00, 0xFF, level: 125);
        Cycles(up, 54 * 30);
        Assert.Equal(127, up.Dmc.Level); // 125 + 2 = 127, then no further increase (only below 126)

        var down = PlayByte(0x00, 0x00, level: 2);
        Cycles(down, 54 * 30);
        Assert.Equal(0, down.Dmc.Level);

        var top = PlayByte(0x00, 0xFF, level: 126);
        Cycles(top, 54 * 30);
        Assert.Equal(126, top.Dmc.Level); // 126 is not below 126

        var bottom = PlayByte(0x00, 0x00, level: 1);
        Cycles(bottom, 54 * 30);
        Assert.Equal(1, bottom.Dmc.Level); // 1 is not above 1
    }

    [Fact]
    public void Loop_Restarts_Sample()
    {
        var apu = PlayByte(0x40, 0x55); // loop, no IRQ

        Assert.Equal(1, apu.Dmc.BytesRemaining); // restarted at once: the one byte is still to come
        Assert.False(apu.Dmc.IrqFlag);
        Assert.Equal(0x10, apu.ReadRegister(0x4015) & 0x10);
        Assert.Equal(0xC000, apu.DmcDmaRequest.Address); // set by the restart, ready for the second pass

        // The output unit empties the buffer and the same address is asked for again.
        RunUntilDma(apu);
        Assert.Equal(0xC000, apu.DmcDmaRequest.Address);
        Assert.False(apu.DmcDmaRequest.IsLoad);
    }

    [Fact]
    public void Loop_With_Irq_Enabled_Does_Not_Raise_The_Irq()
    {
        // $4010 = $C0: IRQ enable and loop. The IRQ is raised only when the sample ends without looping (nesdev "APU DMC").
        var apu = PlayByte(0xC0, 0x55);

        Assert.False(apu.Dmc.IrqFlag);
        Assert.False(apu.IrqLine);
        Assert.Equal(0, apu.ReadRegister(0x4015) & 0x80);
        Assert.Equal(1, apu.Dmc.BytesRemaining); // looped: the sample started again

        // Still no IRQ after a second pass of the sample.
        RunUntilDma(apu);
        apu.CompleteDmcDma(0x55);
        Cycles(apu, 54 * 10);
        Assert.False(apu.Dmc.IrqFlag);
    }

    [Fact]
    public void Irq_Raised_At_End_When_Enabled_And_Not_Looping()
    {
        var apu = PlayByte(0x80, 0x55);

        Assert.True(apu.Dmc.IrqFlag);
        Assert.True(apu.IrqLine);
        Assert.Equal(0x80, apu.ReadRegister(0x4015) & 0x80);
        Assert.Equal(0, apu.ReadRegister(0x4015) & 0x10); // no bytes left

        apu.WriteRegister(0x4015, 0x00); // any $4015 write clears it
        Assert.False(apu.IrqLine);
    }

    [Fact]
    public void Irq_Is_Cleared_By_Clearing_Bit7_Of_4010()
    {
        var apu = PlayByte(0x80, 0x55);
        Assert.True(apu.Dmc.IrqFlag);

        apu.WriteRegister(0x4010, 0x0F);

        Assert.False(apu.Dmc.IrqFlag);
    }

    [Fact]
    public void Irq_Is_Not_Raised_Without_The_Enable_Bit()
    {
        var apu = PlayByte(0x00, 0x55);

        Assert.False(apu.Dmc.IrqFlag);
        Assert.Equal(0, apu.ReadRegister(0x4015) & 0x80);
    }

    [Fact]
    public void Load_Dma_Is_Requested_On_A_Get_Cycle_Three_Or_Four_Cycles_After_The_4015_Write()
    {
        for (int pre = 0; pre < 2; pre++)
        {
            var apu = Create();
            Cycles(apu, 20 + pre);
            apu.WriteRegister(0x4012, 0x01);
            apu.WriteRegister(0x4013, 0x01);
            long write = apu.CycleCount;
            apu.WriteRegister(0x4015, 0x10);

            int after = RunUntilDma(apu);

            Assert.InRange(after, 3, 4);
            Assert.Equal(0, (write + after) & 1); // get cycles are the even ones
            Assert.True(apu.DmcDmaRequest.IsLoad);
            Assert.Equal(0xC040, apu.DmcDmaRequest.Address);
        }
    }

    [Fact]
    public void Disabling_Stops_The_Reader_But_Keeps_The_Buffer()
    {
        var apu = Create();
        apu.WriteRegister(0x4013, 0x01); // 17 bytes
        apu.WriteRegister(0x4015, 0x10);
        RunUntilDma(apu);
        apu.CompleteDmcDma(0xAA);
        Assert.Equal(16, apu.Dmc.BytesRemaining);

        apu.WriteRegister(0x4015, 0x00);

        Assert.Equal(0, apu.Dmc.BytesRemaining);
        Assert.Equal(0, apu.ReadRegister(0x4015) & 0x10);
        Assert.False(apu.Dmc.BufferEmpty); // dmc_tests/buffer_retained
    }

    [Fact]
    public void Reader_Address_Wraps_From_FFFF_To_8000()
    {
        var apu = Create();
        apu.WriteRegister(0x4012, 0xFF); // $FFC0
        apu.WriteRegister(0x4013, 0xFF); // 4081 bytes: runs past the end of the address space
        apu.WriteRegister(0x4010, 0x0F);
        apu.WriteRegister(0x4015, 0x10);
        RunUntilDma(apu);
        int fetched = 0;
        while (apu.DmcDmaRequest.Address != 0x8000 && fetched < 100)
        {
            apu.CompleteDmcDma(0);
            fetched++;
            RunUntilDma(apu);
        }

        Assert.Equal(0x40, fetched); // $FFC0..$FFFF, then $8000
    }

    [Fact]
    public void Reset_Clears_Bytes_And_Interrupt_Like_4015_Zero()
    {
        var apu = PlayByte(0x80, 0x55);
        apu.WriteRegister(0x4013, 0x05);
        apu.WriteRegister(0x4015, 0x10);

        apu.Reset();

        Assert.Equal(0, apu.Dmc.BytesRemaining);
        Assert.False(apu.Dmc.IrqFlag);
        Assert.False(apu.DmcDmaPending);
    }

    [Fact]
    public void Mixer_Receives_The_Dmc_Level()
    {
        var apu = Create();
        float silent = apu.Output();

        apu.WriteRegister(0x4011, 0x7F);

        Assert.True(apu.Output() > silent);
        Assert.Equal(NesMixer.Tnd(0, 0, 127), apu.Output() - NesMixer.Pulse(0), 4);
    }
}
