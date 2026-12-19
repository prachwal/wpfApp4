using WpfApp4.Emu.Devices.V9938;

namespace WpfApp4.Emu.Machines.Msx.Tests;

public sealed class VattHardwareTimingTests
{
    [Theory]
    [InlineData(6, false, 18)]
    [InlineData(8, false, 18)]
    [InlineData(10, false, 18)]
    [InlineData(14, false, 18)]
    [InlineData(6, true, 8)]
    [InlineData(8, true, 8)]
    [InlineData(10, true, 8)]
    [InlineData(14, true, 8)]
    public void CpuWriteUsesBitmapSlotAndCompetesWithCommand(byte mode, bool spritesOff, int cycles)
    {
        // Measured bitmap slots: 162 with sprites, 102 without, after a
        // request at clock 60 becomes eligible at clock 99. A Z80 T-state is 6 clocks.
        // https://openmsx.org/vdp-vram-timing/vdp-timing.html#cpu-and-command-reads-writes
        var vdp = new V9938();
        Register(vdp, 0, mode);
        Register(vdp, 1, 0x40);
        Register(vdp, 8, spritesOff ? (byte)2 : (byte)0);
        Register(vdp, 40, 128);
        Register(vdp, 42, 100);
        Register(vdp, 44, 0xFF);
        Register(vdp, 15, 2);
        // Set the CPU write address separately from the command destination.
        vdp.Write(1, 0);
        vdp.Write(1, 0x70);
        Register(vdp, 46, 0xC0);
        vdp.Advance(10);
        var withoutCpu = new V9938();
        withoutCpu.RestoreState(vdp.CaptureState());
        vdp.Write(0, 0xA5);
        vdp.Advance(cycles - 1);
        Assert.Equal(0, vdp.ReadDisplayByte(0x3000));
        vdp.Advance(1);
        Assert.Equal(0xA5, vdp.ReadDisplayByte(0x3000));
        Assert.NotEqual(0, vdp.Read(1) & 1);
        withoutCpu.Advance(cycles);
        // OUT (98h),A requests every 12 Z80 T-states compete with the command.
        for (int i = 0; i < 50; i++)
        {
            vdp.Write(0, 0xA5);
            vdp.Advance(12);
            withoutCpu.Advance(12);
        }
        int WrittenBytes(V9938 device) => Enumerable.Range(0, 512).Count(i => device.ReadDisplayByte(i) == 0xFF);
        int withCpuCount = WrittenBytes(vdp), withoutCpuCount = WrittenBytes(withoutCpu);
        Assert.True(withCpuCount <= withoutCpuCount);
        // The hardware study found a clear slowdown with sprites enabled;
        // with sprites disabled the command can use otherwise idle slots.
        if (!spritesOff) Assert.True(withCpuCount < withoutCpuCount);
    }

    private static void Register(V9938 vdp, byte register, byte value)
    {
        vdp.Write(1, value);
        vdp.Write(1, (byte)(0x80 | register));
    }

    // VATT 0.6, Sony HB-F1XD, V9938, 60 Hz, zero additional waits, direct writes.
    // https://docs.google.com/spreadsheets/d/16uGdJ7JT1MWZ4qQLUDrGk1Wfw3w_EbaMpoS_fxeSJuI/edit
    [Theory]
    [InlineData(0, 0x10, true, true, 19)]
    [InlineData(0, 0x10, true, false, 19)]
    [InlineData(0, 0x10, false, false, 19)]
    [InlineData(4, 0x10, true, true, 19)]
    [InlineData(4, 0x10, true, false, 19)]
    [InlineData(4, 0x10, false, false, 19)]
    [InlineData(0, 0, true, true, 17)]
    [InlineData(0, 0, true, false, 17)]
    [InlineData(0, 0, false, false, 17)]
    [InlineData(2, 0, true, true, 17)]
    [InlineData(2, 0, true, false, 17)]
    [InlineData(2, 0, false, false, 17)]
    [InlineData(0, 8, true, true, 17)]
    [InlineData(0, 8, true, false, 17)]
    [InlineData(0, 8, false, false, 17)]
    [InlineData(4, 0, true, true, 17)]
    [InlineData(4, 0, true, false, 17)]
    [InlineData(4, 0, false, false, 17)]
    [InlineData(6, 0, true, true, 17)]
    [InlineData(6, 0, true, false, 14)]
    [InlineData(6, 0, false, false, 12)]
    [InlineData(8, 0, true, true, 17)]
    [InlineData(8, 0, true, false, 14)]
    [InlineData(8, 0, false, false, 12)]
    [InlineData(10, 0, true, true, 17)]
    [InlineData(10, 0, true, false, 14)]
    [InlineData(10, 0, false, false, 12)]
    [InlineData(14, 0, true, true, 17)]
    [InlineData(14, 0, true, false, 14)]
    [InlineData(14, 0, false, false, 12)]
    public void CompareDirectWritesWithSonyHbF1Xd(byte r0, byte r1, bool display, bool sprites, int hardwareMinimum)
    {
        var vdp = new V9938();
        void Register(int index, byte value)
        {
            vdp.Write(1, value);
            vdp.Write(1, (byte)(0x80 | index));
        }
        Register(0, r0);
        Register(1, (byte)(r1 | (display ? 0x40 : 0)));
        Register(8, sprites ? (byte)0 : (byte)2);
        foreach (int interval in new[] { 12, 14, 17, 18, 19 })
        {
            int failed = 0;
            for (int phase = 0; phase < 228; phase++)
            {
                Array.Clear(vdp.Vram, 0, 256);
                Array.Clear(vdp.Vram, 0x10000, 128);
                vdp.Write(1, 0); vdp.Write(1, 0x40);
                for (int i = 0; i < 256; i++)
                {
                    vdp.Write(0, 0xA5);
                    vdp.Advance(interval);
                }
                vdp.Advance(40);
                for (int address = 0; address < 256; address++)
                    if (vdp.ReadDisplayByte(address) != 0xA5) { failed++; break; }
                // Visit each CPU-aligned horizontal phase on successive runs.
                int currentPhase = (phase + 256 * interval + 40) % 228;
                vdp.Advance((phase + 1 - currentPhase + 228) % 228);
            }
            Assert.True((interval >= hardwareMinimum) == (failed == 0),
                $"R0={r0}, R1={r1}, display={display}, sprites={sprites}, interval={interval}, failed phases={failed}");
        }
    }
}
