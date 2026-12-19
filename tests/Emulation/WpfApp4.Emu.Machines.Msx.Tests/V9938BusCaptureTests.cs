using WpfApp4.Emu.Devices.V9938;

namespace WpfApp4.Emu.Machines.Msx.Tests;

public sealed class V9938BusCaptureTests
{
    [Theory]
    [InlineData(8, 171, 0x5580, false)]
    [InlineData(10, 84, 0x2A00, true)]
    public void BitmapPixelsUseAddressesFromScreenSixAndSevenCapture(
        byte modeRegister, int line, int firstPhysicalAddress, bool interleaved)
    {
        // The first eight video reads in screen6sprites.txt and screen7sprites.txt
        // are 05580..05587 and 02A00..02A07 respectively, in one DRAM bank.
        // https://github.com/m9710797/vdp-timing-measurements/tree/1193f9adce75ca114e71199d8ca583a8508081ba/8.final-analysis
        var vdp = new V9938();
        void Register(byte index, byte value)
        {
            vdp.Write(1, value);
            vdp.Write(1, (byte)(0x80 | index));
        }
        Register(0, modeRegister);
        Register(1, 0x40);
        Register(8, 0x22); // Disable sprites and make color zero opaque.
        Register(16, 0);
        for (int color = 0; color < 16; color++)
        {
            vdp.Write(2, (byte)((color & 7) << 4));
            vdp.Write(2, (byte)((color >> 3) * 7));
        }
        for (int i = 0; i < 8; i++)
            vdp.Vram[firstPhysicalAddress + i] = interleaved ? (byte)(0x12 + i * 0x11) : (byte)(0x1B + i * 0x11);
        var frame = new uint[V9938.FrameSize];
        vdp.RenderLine(frame, line, updateStatus: false);
        int row = ((V9938.FrameHeight - vdp.ScreenHeight) / 2 + line) * V9938.FrameWidth + 24;
        for (int i = 0; i < 8; i++)
        {
            byte packed = vdp.Vram[firstPhysicalAddress + i];
            int bits = interleaved ? 4 : 2;
            int pixels = 8 / bits;
            int x = i * 4;
            for (int pixel = 0; pixel < pixels; pixel++)
            {
                int color = (packed >> (8 - bits * (pixel + 1))) & ((1 << bits) - 1);
                uint expected = 0xFF000000u | (uint)((color & 7) * 255 / 7 << 16)
                    | (uint)((color >> 3) * 255 << 8);
                Assert.Equal(expected, frame[row + x + pixel]);
            }
        }
    }

    [Theory]
    [InlineData(false, false, false, 170, 114)]
    [InlineData(true, false, false, 139, 114)]
    [InlineData(true, true, false, 72, 106)]
    [InlineData(false, false, true, 170, 114)]
    [InlineData(true, false, true, 139, 117)]
    [InlineData(true, true, true, 74, 104)]
    public void HmmvCompetesWithCpuLikeScreenFiveBusCapture(
        bool display, bool sprites, bool read, int commandWrites, int cpuAccesses)
    {
        // Counts of W.d and CPU accesses in scr5-{dispOff,sprOff,sprOn}-hmmv-{rdCpu,wrCpu}-1.txt.
        // https://github.com/m9710797/vdp-timing-measurements/tree/1193f9adce75ca114e71199d8ca583a8508081ba/part2/5.slots
        var vdp = new V9938();
        void Register(byte index, byte value)
        {
            vdp.Write(1, value);
            vdp.Write(1, (byte)(0x80 | index));
        }
        Register(0, 6);
        Register(1, display ? (byte)0x40 : (byte)0);
        Register(8, sprites ? (byte)0 : (byte)2);
        Register(14, 4); // CPU writes to a separate VRAM region at 10000h.
        vdp.Write(1, 0); vdp.Write(1, read ? (byte)0 : (byte)0x40);
        Register(15, 2);
        Register(40, 0); Register(41, 1);
        Register(42, 32);
        Register(44, 0xFF);
        Register(46, 0xC0);
        // The capture covers active scanlines. Stop before vertical blanking.
        for (int requests = 0; requests < 1900; requests++)
        {
            if (read) vdp.Read(0);
            else vdp.Write(0, 0xA5);
            vdp.Advance(12); // Approximately 71.5 VDP clocks between measured requests.
        }
        Assert.NotEqual(0, vdp.Read(1) & 1);
        int completed = vdp.Vram.AsSpan(0, 4096).Count((byte)0xFF);
        int accepted = read ? vdp.CaptureState().Address - 0x10000
            : vdp.Vram.AsSpan(0x10000, 0x10000).Count((byte)0xA5);
        Assert.True(completed > 500);
        Assert.True(accepted > 0);
        double ratio = (double)completed / accepted;
        double measured = (double)commandWrites / cpuAccesses;
        Assert.InRange(ratio, measured * 0.85, measured * 1.15);
        foreach (byte mode in new byte[] { 8, 10 })
            CheckCommand(mode, 0xC0, display, sprites, read, commandWrites, cpuAccesses);
    }

    [Theory]
    [InlineData(0xD0, false, false, false, 94, 116)]
    [InlineData(0xD0, true, false, false, 80, 114)]
    [InlineData(0xD0, true, true, false, 39, 108)]
    [InlineData(0xE0, false, false, false, 120, 115)]
    [InlineData(0xE0, true, false, false, 105, 114)]
    [InlineData(0xE0, true, true, false, 39, 107)]
    [InlineData(0x90, false, false, false, 66, 113)]
    [InlineData(0x90, true, false, false, 58, 115)]
    [InlineData(0x90, true, true, false, 25, 106)]
    [InlineData(0x80, false, false, false, 86, 114)]
    [InlineData(0x80, true, false, false, 69, 111)]
    [InlineData(0x80, true, true, false, 36, 107)]
    [InlineData(0xD0, false, false, true, 92, 115)]
    [InlineData(0xD0, true, false, true, 79, 115)]
    [InlineData(0xD0, true, true, true, 38, 105)]
    [InlineData(0xE0, false, false, true, 118, 114)]
    [InlineData(0xE0, true, false, true, 104, 114)]
    [InlineData(0xE0, true, true, true, 40, 107)]
    [InlineData(0x90, false, false, true, 67, 114)]
    [InlineData(0x90, true, false, true, 59, 114)]
    [InlineData(0x90, true, true, true, 24, 108)]
    [InlineData(0x80, false, false, true, 85, 114)]
    [InlineData(0x80, true, true, true, 38, 105)]
    public void CommandsCompeteWithCpuLikeScreenFiveBusCapture(
        byte command, bool display, bool sprites, bool read, int commandWrites, int cpuAccesses)
    {
        // W.d and W.w / R.r counts in the corresponding scr5-*-{wrCpu,rdCpu}-1 captures.
        // https://github.com/m9710797/vdp-timing-measurements/tree/1193f9adce75ca114e71199d8ca583a8508081ba/part2/5.slots
        // SCREEN 6/7 are projections of the shared bitmap timing, not direct command captures.
        foreach (byte mode in new byte[] { 6, 8, 10 })
            CheckCommand(mode, command, display, sprites, read, commandWrites, cpuAccesses);
    }

    private static void CheckCommand(byte mode, byte command, bool display, bool sprites, bool read,
        int commandWrites, int cpuAccesses)
    {
        var vdp = new V9938();
        void Register(byte index, byte value)
        {
            vdp.Write(1, value);
            vdp.Write(1, (byte)(0x80 | index));
        }
        int stride = mode == 10 ? 256 : 128;
        int Physical(int address) => mode == 10 ? (address >> 1) | ((address & 1) << 16) : address;
        for (int address = 0; address < stride * 128; address++) vdp.Vram[Physical(address)] = 0xFF;
        Register(0, mode);
        Register(1, display ? (byte)0x40 : (byte)0);
        Register(8, sprites ? (byte)0 : (byte)2);
        Register(14, 6);
        vdp.Write(1, 0); vdp.Write(1, read ? (byte)0 : (byte)0x40);
        Register(15, 2);
        Register(38, 128);
        Register(40, 0); Register(41, mode == 6 ? (byte)1 : (byte)2);
        Register(42, 128); Register(44, 0xFF);
        Register(46, command);
        for (int request = 0; request < 1900; request++)
        {
            if (read) vdp.Read(0);
            else vdp.Write(0, 0xA5);
            vdp.Advance(12);
        }
        Assert.NotEqual(0, vdp.Read(1) & 1);
        int writes = 0;
        for (int address = stride * 128; address < stride * 256; address++)
        {
            byte value = vdp.Vram[Physical(address)];
            if (command >= 0xC0) writes += value == 0xFF ? 1 : 0;
            else
            {
                int bits = mode == 8 ? 2 : 4;
                for (int shift = 0; shift < 8; shift += bits)
                    if (((value >> shift) & ((1 << bits) - 1)) != 0) writes++;
            }
        }
        int accepted = read ? vdp.CaptureState().Address - 0x18000 : 0;
        if (!read)
            for (int address = 0x18000; address < 0x20000; address++)
                if (vdp.Vram[Physical(address)] == 0xA5) accepted++;
        Assert.True(writes > 0 && accepted > 0);
        double ratio = (double)writes / accepted;
        double measured = (double)commandWrites / cpuAccesses;
        Assert.InRange(ratio, measured * 0.85, measured * 1.15);
    }

    [Theory]
    [InlineData(6, false, false, 48)]
    [InlineData(6, true, false, 64)]
    [InlineData(6, true, true, 64)]
    [InlineData(8, false, false, 48)]
    [InlineData(8, true, false, 64)]
    [InlineData(8, true, true, 64)]
    [InlineData(10, false, false, 48)]
    [InlineData(10, true, false, 64)]
    [InlineData(10, true, true, 64)]
    public void HmmvUsesSharedBitmapSlots(byte modeRegister, bool display, bool sprites, int measured)
    {
        // /RAS-aligned HMMV writes in the active portion of these physical captures:
        // https://github.com/m9710797/vdp-timing-measurements/tree/1193f9adce75ca114e71199d8ca583a8508081ba/part2/5.slots
        // scr5-{dispOff,sprOff,sprOn}-hmmv-noCpu-1.txt, respectively
        // 49→97, 343→407 and 381→445. Times are VDP clocks. SCREEN 6/7
        // use the shared bitmap slot schedule; these cases check that inference.
        var vdp = new V9938();
        void Register(byte index, byte value)
        {
            vdp.Write(1, value);
            vdp.Write(1, (byte)(0x80 | index));
        }
        Register(0, modeRegister); // SCREEN 5, 6 or 7
        Register(1, display ? (byte)0x40 : (byte)0);
        Register(8, sprites ? (byte)0 : (byte)2);
        Register(40, 0); Register(41, modeRegister == 6 ? (byte)1 : (byte)2);
        Register(42, 8);
        Register(44, 0xFF);
        Register(46, 0xC0); // HMMV

        int next = 0, previousClock = -1, previousLine = -1, intervals = 0, total = 0;
        for (int cycle = 1; cycle < 30_000 && next < 1024; cycle++)
        {
            vdp.Advance(1);
            while (next < 1024 && vdp.Vram[modeRegister == 10 ? (next >> 1) | ((next & 1) << 16) : next] == 0xFF)
            {
                int clock = cycle * 6;
                int line = clock / 1368, phase = clock % 1368;
                // Exclude horizontal blanking and transitions between scanlines.
                if (phase is >= 300 and <= 1100 && previousLine == line
                    && previousClock % 1368 >= 300)
                {
                    total += clock - previousClock;
                    intervals++;
                }
                previousClock = clock;
                previousLine = line;
                next++;
            }
        }
        Assert.Equal(1024, next);
        Assert.True(intervals >= 20);
        double average = (double)total / intervals;
        Assert.InRange(average, measured - 4.0, measured + 4.0);
    }
}
