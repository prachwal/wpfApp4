using WpfApp4.Emu.Devices.V9938;
using WpfApp4.Emu.Cpu.Z80;

namespace WpfApp4.Emu.Machines.Msx.Tests;

public sealed class Msx2Tests
{
    [Fact]
    public void MsxMachineIncludesM1WaitInPortTiming()
    {
        byte[] bios = new byte[0x8000];
        byte[] program = [0x00, 0x3E, 0x66, 0xD3, 0x98]; // NOP; LD A,66; OUT (98),A
        program.CopyTo(bios, 0);
        var built = MsxMachine.Create(bios, msx2SubRom: new byte[0x4000]);
        var bus = Assert.IsType<MsxBus>(built.Machine.Bus);
        built.Machine.Run(25, CancellationToken.None);
        Assert.Equal(25, built.Machine.TotalCpuCycles); // 5 + 8 + 12
        Assert.Equal(25 * 6 % 1368, bus.Vdp2!.CaptureState().VramTiming!.Phase);
        bus.Advance(20);
        Assert.Equal(0x66, bus.Vdp2.Vram[0]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void M1WaitMovesPortAccessInBothExecutionPaths(bool trackPins)
    {
        byte[] bios = new byte[0x8000];
        byte[] program = [0x3E, 0x66, 0xD3, 0x98, 0xDB, 0x99];
        program.CopyTo(bios, 0);
        var bus = new MsxBus(new MsxMemory(bios, msx2: true, subRom: new byte[0x4000]),
            new MsxKeyboard(MsxKeyboard.ForBios(bios)));
        List<int> times = [];
        var cpu = new CpuZ80(bus, bus) { M1Wait = true, TrackPins = trackPins,
            PortAccessStarting = t => { times.Add(t); bus.SynchronizePortAccess(t); } };
        var reference = new V9938();
        int load = cpu.Step().Cycles; bus.Advance(load); reference.Advance(load);
        int output = cpu.Step().Cycles; bus.Advance(output);
        Assert.Equal(8, load); Assert.Equal(12, output);
        reference.Advance(10); reference.Write(0x98, 0x66); reference.Advance(2);
        Assert.Equal(reference.CaptureState().VramTiming, bus.Vdp2!.CaptureState().VramTiming);
        int input = cpu.Step().Cycles; bus.Advance(input);
        reference.Advance(10); byte status = reference.Read(0x99); reference.Advance(2);
        Assert.Equal(12, input); Assert.Equal(status, cpu.GetRegister("A"));
        Assert.Equal(reference.CaptureState().VramTiming, bus.Vdp2.CaptureState().VramTiming);
        Assert.Collection(times, t => Assert.Equal(10, t), t => Assert.Equal(10, t));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CpuPortAccessAdvancesVdpAtTheBusTState(bool trackPins)
    {
        byte[] bios = new byte[0x8000];
        byte[] program = [0x3E, 0x66, 0xD3, 0x98, 0xDB, 0x99]; // LD A,66; OUT (98),A; IN A,(99)
        program.CopyTo(bios, 0);
        var bus = new MsxBus(new MsxMemory(bios, msx2: true, subRom: new byte[0x4000]),
            new MsxKeyboard(MsxKeyboard.ForBios(bios)));
        var cpu = new CpuZ80(bus, bus) { TrackPins = trackPins, PortAccessStarting = bus.SynchronizePortAccess };
        var reference = new V9938();
        List<int> times = [];
        cpu.PortAccessStarting = t => { times.Add(t); bus.SynchronizePortAccess(t); };
        int load = cpu.Step().Cycles;
        Assert.Equal(7, load); bus.Advance(load); reference.Advance(load);
        int output = cpu.Step().Cycles;
        Assert.Equal(11, output); bus.Advance(output);
        reference.Advance(9); reference.Write(0x98, 0x66); reference.Advance(2);
        Assert.Equal(reference.CaptureState().VramTiming, bus.Vdp2!.CaptureState().VramTiming);
        int input = cpu.Step().Cycles;
        Assert.Equal(11, input); bus.Advance(input);
        reference.Advance(9); byte status = reference.Read(0x99); reference.Advance(2);
        Assert.Equal(status, cpu.GetRegister("A"));
        Assert.Equal(reference.CaptureState().VramTiming, bus.Vdp2.CaptureState().VramTiming);
        Assert.Collection(times, t => Assert.Equal(9, t), t => Assert.Equal(9, t));
    }

    [Theory]
    [InlineData(8, true)]
    [InlineData(10, false)]
    public void StatusReadSamplesTheRasterAtThePortAccess(int cyclesToVblank, bool vblank)
    {
        byte[] bios = new byte[0x8000];
        bios[0] = 0xDB; bios[1] = 0x99; // IN A,(99h)
        var bus = new MsxBus(new MsxMemory(bios, msx2: true, subRom: new byte[0x4000]),
            new MsxKeyboard(MsxKeyboard.ForBios(bios)));
        var cpu = new CpuZ80(bus, bus) { PortAccessStarting = bus.SynchronizePortAccess };
        bus.Advance(193 * MsxModel.CyclesPerLine - cyclesToVblank);
        int cycles = cpu.Step().Cycles;
        bus.Advance(cycles);
        Assert.Equal(vblank, (cpu.GetRegister("A") & 0x80) != 0);
    }

    [Fact]
    public void RepeatingBlockIoAdvancesEachInstructionOnlyOnce()
    {
        byte[] bios = new byte[0x8000];
        bios[0] = 0xED; bios[1] = 0xB3; // OTIR
        bios[0x100] = 0x12; bios[0x101] = 0x34;
        var bus = new MsxBus(new MsxMemory(bios, msx2: true, subRom: new byte[0x4000]),
            new MsxKeyboard(MsxKeyboard.ForBios(bios)));
        List<int> times = [];
        var cpu = new CpuZ80(bus, bus) { PortAccessStarting = t => { times.Add(t); bus.SynchronizePortAccess(t); } };
        cpu.SetRegister("BC", 0x0298); cpu.SetRegister("HL", 0x0100);
        int first = cpu.Step().Cycles; bus.Advance(first);
        int second = cpu.Step().Cycles; bus.Advance(second);
        Assert.Equal(21, first); Assert.Equal(16, second);
        Assert.Collection(times, t => Assert.Equal(14, t), t => Assert.Equal(14, t));
        Assert.Equal((first + second) * 6, bus.Vdp2!.CaptureState().VramTiming!.Phase);
        bus.Advance(20); // The last write is still waiting for a VRAM slot.
        Assert.Equal(0x12, bus.Vdp2.Vram[0]); Assert.Equal(0x34, bus.Vdp2.Vram[1]);
    }

    [Fact]
    public void PalTimingIsLatchedAtFrameBoundaryAndRestored()
    {
        byte[] bios = new byte[0x8000];
        var bus = new MsxBus(new MsxMemory(bios, msx2: true, subRom: new byte[0x4000]),
            new MsxKeyboard(MsxKeyboard.ForBios(bios)));
        var vdp = bus.Vdp2!;
        Register(vdp, 9, 2);
        bus.Advance(262 * MsxModel.CyclesPerLine - 1);
        Assert.Equal(262, vdp.FrameLines);
        bus.Advance(1);
        Assert.Equal(313, vdp.FrameLines);
        bus.Advance(280 * MsxModel.CyclesPerLine);
        Assert.Equal(280, vdp.CaptureState().VramTiming!.Line);
        var deviceState = vdp.CaptureState();
        var busState = bus.CaptureState();
        Register(vdp, 9, 0);
        bus.Advance(33 * MsxModel.CyclesPerLine);
        Assert.Equal(262, vdp.FrameLines);
        vdp.RestoreState(deviceState); bus.RestoreState(busState);
        Assert.Equal(313, vdp.FrameLines);
        bus.Advance(33 * MsxModel.CyclesPerLine);
        Assert.Equal(313, vdp.FrameLines);
        Assert.Equal(0, vdp.CaptureState().VramTiming!.Line);
    }

    [Theory]
    [InlineData(0, 0x40, 0, 17)]
    [InlineData(0, 0x40, 2, 17)]
    [InlineData(0, 0, 2, 17)]
    [InlineData(0, 0x10, 0, 8)]
    [InlineData(6, 0x40, 0, 16)]
    [InlineData(6, 0x40, 2, 8)]
    [InlineData(6, 0, 2, 7)]
    [InlineData(8, 0x40, 0, 16)]
    [InlineData(8, 0x40, 2, 8)]
    [InlineData(8, 0, 2, 7)]
    [InlineData(10, 0x40, 0, 16)]
    [InlineData(10, 0x40, 2, 8)]
    [InlineData(10, 0, 2, 7)]
    [InlineData(14, 0x40, 0, 16)]
    [InlineData(14, 0x40, 2, 8)]
    [InlineData(14, 0, 2, 7)]
    public void CpuVramUsesTheModeSpecificSlotTable(byte r0, byte r1, byte r8, int cycles)
    {
        var vdp = new V9938();
        Register(vdp, 0, r0); Register(vdp, 1, r1); Register(vdp, 8, r8);
        vdp.Write(0, 0xA5);
        vdp.Advance(cycles - 1);
        Assert.Equal(0, vdp.ReadDisplayByte(0));
        vdp.Advance(1);
        Assert.Equal(0xA5, vdp.ReadDisplayByte(0));
    }

    [Theory]
    [InlineData(0x90, 8, 2173, 1451, 5)]
    [InlineData(0xD0, 8, 1462, 1052, 10)]
    [InlineData(0xE0, 8, 1377, 790, 10)]
    [InlineData(0x90, 4, 566, 374, 10)]
    [InlineData(0xD0, 4, 379, 292, 5)]
    [InlineData(0xE0, 4, 362, 227, 10)]
    [InlineData(0x70, 4, 115, 100, 5)]
    [InlineData(0x70, 8, 235, 197, 5)]
    [InlineData(0xC0, 4, 224, 180, 5)]
    [InlineData(0xC0, 8, 791, 614, 5)]
    [InlineData(0x80, 4, 432, 304, 10)]
    [InlineData(0x80, 8, 1625, 1131, 10)]
    public void CommandTimingDisplayPenaltyTracksMeasuredV9938(byte command, int size, int active, int blank, int tolerance)
        => AssertCommandTiming(command, size, size, active, blank, tolerance);

    [Theory]
    [InlineData(0x90, 4, 8, 1149, 744, 10)]
    [InlineData(0x90, 8, 4, 1069, 720, 10)]
    [InlineData(0xD0, 4, 8, 778, 575, 10)]
    [InlineData(0xD0, 8, 4, 735, 528, 10)]
    [InlineData(0xC0, 4, 8, 441, 351, 10)]
    [InlineData(0xC0, 8, 4, 399, 311, 10)]
    [InlineData(0x80, 4, 8, 888, 606, 10)]
    [InlineData(0x80, 8, 4, 799, 564, 10)]
    [InlineData(0x70, 4, 8, 213, 174, 5)]
    [InlineData(0x70, 8, 4, 213, 174, 5)]
    public void RectangularCommandsTrackMeasuredV9938(byte command, int width, int height, int active, int blank, int tolerance)
        => AssertCommandTiming(command, width, height, active, blank, tolerance);

    [Theory]
    [InlineData(0x90, 4, 395, 374)]
    [InlineData(0x90, 8, 1460, 1451)]
    [InlineData(0xD0, 4, 308, 292)]
    [InlineData(0xD0, 8, 1104, 1052)]
    [InlineData(0xE0, 4, 252, 227)]
    [InlineData(0xE0, 8, 868, 790)]
    [InlineData(0xC0, 4, 207, 180)]
    [InlineData(0xC0, 8, 735, 614)]
    [InlineData(0x80, 4, 351, 304)]
    [InlineData(0x80, 8, 1364, 1131)]
    [InlineData(0x70, 4, 105, 100)]
    [InlineData(0x70, 8, 212, 197)]
    public void CommandTimingWithoutSpritesTracksMeasuredV9938(byte command, int size, int active, int blank)
        => AssertCommandTiming(command, size, size, active, blank, 10, spritesOff: true);

    [Theory]
    [InlineData(0x90, 4, 8, 792, 744)]
    [InlineData(0x90, 8, 4, 734, 720)]
    [InlineData(0xD0, 4, 8, 612, 575)]
    [InlineData(0xD0, 8, 4, 554, 528)]
    [InlineData(0xC0, 4, 8, 408, 351)]
    [InlineData(0xC0, 8, 4, 365, 311)]
    [InlineData(0x80, 4, 8, 712, 606)]
    [InlineData(0x80, 8, 4, 680, 564)]
    [InlineData(0x70, 4, 8, 188, 174)]
    [InlineData(0x70, 8, 4, 212, 197)]
    public void RectangularCommandsWithoutSpritesTrackMeasuredV9938(byte command, int width, int height, int active, int blank)
        => AssertCommandTiming(command, width, height, active, blank, 12, spritesOff: true);

    [Fact]
    public void LogicalCopyTracksMeasuredMatrix()
    {
        // cmdcycles N-2N8 minus N-3N8, rows are heights, columns are widths.
        // Differences combine two measured minima; the sprite-on 4x8 case differs
        // by three cycles even in the published openMSX comparison.
        int[,] penalties =
        {
            { 0, 1, 3, 3, 4, 6, 7, 8 }, { 2, 4, 6, 9, 12, 9, 14, 14 },
            { 3, 7, 9, 11, 13, 12, 13, 9 }, { 4, 9, 13, 21, 23, 18, 15, 14 },
            { 6, 10, 14, 27, 27, 28, 26, 17 }, { 7, 13, 16, 32, 32, 32, 31, 14 },
            { 9, 14, 20, 39, 33, 37, 41, 14 }, { 9, 19, 24, 48, 44, 40, 44, 9 }
        };
        int[,] sprites =
        {
            { 5, 16, 24, 39, 47, 61, 73, 85 }, { 20, 43, 62, 91, 101, 130, 147, 175 },
            { 31, 78, 96, 139, 154, 201, 212, 266 }, { 43, 106, 131, 192, 223, 279, 281, 349 },
            { 55, 138, 170, 246, 276, 343, 355, 444 }, { 67, 172, 209, 298, 329, 412, 419, 542 },
            { 85, 201, 251, 348, 382, 489, 488, 631 }, { 104, 234, 295, 405, 451, 563, 558, 722 }
        };
        for (int height = 1; height <= 8; height++)
        for (int width = 1; width <= 8; width++)
        {
            int expected = penalties[height - 1, width - 1];
            AssertCommandTiming(0x90, width, height, expected, 0, 2, spritesOff: true);
            expected = sprites[height - 1, width - 1];
            AssertCommandTiming(0x90, width, height, expected, 0, 3);
        }
    }

    [Theory]
    [InlineData("N")]
    [InlineData("S")]
    public void CommandsTrackScreen8HardwareReports(string model)
    {
        string[] conditions = ["Active display", "No sprites", "No display"];
        var reports = new Dictionary<byte, int[,]>[3];
        for (int condition = 0; condition < 3; condition++)
        {
            using Stream stream = typeof(Msx2Tests).Assembly.GetManifestResourceStream($"Cmdcycles.{model}-{condition + 1}N8.MD")!;
            using StreamReader reader = new(stream);
            reports[condition] = CmdcyclesReport.Parse(reader.ReadToEnd(), 8, conditions[condition]);
        }

        var failures = new List<string>();
        int checkedCells = 0;
        foreach (byte command in reports[0].Keys)
        for (int height = 1; height <= 8; height++)
        for (int width = 1; width <= 8; width++)
        for (int condition = 0; condition < 2; condition++)
        {
            int active = reports[condition][command][height - 1, width - 1];
            int blank = reports[2][command][height - 1, width - 1];
            if (active == 20 || blank == 20) continue;
            int emulated = MeasureCommandPenalty(command, width, height, 8, condition == 1);
            checkedCells++;
            if (Math.Abs(emulated - (active - blank)) > 12)
                failures.Add($"{command:X2} {width}x{height} {conditions[condition]}: hardware {active - blank}, emulator {emulated}");
        }
        Assert.True(checkedCells > 0);
        Assert.True(failures.Count == 0, $"{failures.Count}/{checkedCells} differences exceed 12 cycles:\n{string.Join("\n", failures.Take(20))}");
    }

    [HardwareCmdcyclesFact]
    public void CommandsTrackHardwareReportsForScreens5To7()
    {
        string directory = Environment.GetEnvironmentVariable("WPFAPP_MSX_CMDCYCLES_DIR")!;
        string[] conditions = ["Active display", "No sprites", "No display"];
        var failures = new List<string>();
        int checkedCells = 0, clippedCells = 0;
        for (int screen = 5; screen <= 7; screen++)
        {
            var reports = new Dictionary<byte, int[,]>[3];
            for (int condition = 0; condition < 3; condition++)
                reports[condition] = CmdcyclesReport.Parse(
                    File.ReadAllText(Path.Combine(directory, $"{screen}-{condition + 1}.MD")), screen, conditions[condition]);

            foreach (byte command in reports[0].Keys)
            for (int height = 1; height <= 8; height++)
            for (int width = 1; width <= 8; width++)
            for (int condition = 0; condition < 2; condition++)
            {
                int active = reports[condition][command][height - 1, width - 1];
                int blank = reports[2][command][height - 1, width - 1];
                // cmdcycles cannot resolve a duration of 20 cycles or less.
                if (active == 20 || blank == 20) { clippedCells++; continue; }
                int measured = active - blank;
                int emulated = MeasureCommandPenalty(command, width, height, screen, condition == 1);
                checkedCells++;
                if (Math.Abs(emulated - measured) > 12)
                    failures.Add($"SCREEN {screen}, {command:X2}, {width}x{height}, {conditions[condition]}: hardware {measured}, emulator {emulated}");
            }
        }
        Assert.True(checkedCells > 0, $"No measurable cells; {clippedCells} clipped.");
        Assert.True(failures.Count == 0, $"{failures.Count}/{checkedCells} differences exceed 12 cycles ({clippedCells} clipped):\n{string.Join("\n", failures.Take(20))}");
    }

    private static void AssertCommandTiming(byte command, int width, int height, int active, int blank, int tolerance,
        bool spritesOff = false)
    {
        // Philips NMS-8245, SCREEN 8, minimum over 228 CPU start phases.
        // https://github.com/bengalack/cmdcycles/blob/master/data/N-1N8.MD
        // https://github.com/bengalack/cmdcycles/blob/master/data/N-2N8.MD
        // https://github.com/bengalack/cmdcycles/blob/master/data/N-3N8.MD
        // Compare the display penalty to cancel the hardware OUT-to-IN measurement overhead.
        // The internal and hardware measurements can differ by a few CPU cycles.
        int penalty = MeasureCommandPenalty(command, width, height, 8, spritesOff);
        Assert.InRange(penalty, active - blank - tolerance, active - blank + tolerance);
    }

    private static int MeasureCommandPenalty(byte command, int width, int height, int screen, bool spritesOff)
    {
        int Minimum(bool display)
        {
            var vdp = new V9938();
            int minimum = int.MaxValue;
            for (int phase = 0; phase < 228; phase++)
            {
                vdp.Reset();
                Register(vdp, 0, screen switch { 5 => 6, 6 => 8, 7 => 10, 8 => 14, _ => throw new ArgumentOutOfRangeException(nameof(screen)) });
                Register(vdp, 1, display ? (byte)64 : (byte)0);
                Register(vdp, 8, spritesOff ? (byte)2 : (byte)0);
                Register(vdp, 15, 2);
                byte originX = (byte)(256 - width), originY = (byte)(256 - height);
                Register(vdp, 32, originX); Register(vdp, 34, originY);
                Register(vdp, 36, originX); Register(vdp, 38, originY); Register(vdp, 39, 1);
                bool majorY = command == 0x70 && height > width;
                Register(vdp, 45, majorY ? (byte)1 : (byte)0);
                Register(vdp, 40, (byte)(command == 0x70 ? Math.Max(width, height) - 1 : width));
                Register(vdp, 42, (byte)(command == 0x70 ? Math.Min(width, height) - 1 : height));
                vdp.Advance(phase);
                Register(vdp, 46, command);
                int elapsed = 0;
                while ((vdp.Read(1) & 1) != 0 && elapsed < 5000) { vdp.Advance(1); elapsed++; }
                Assert.True(elapsed < 5000);
                minimum = Math.Min(minimum, elapsed);
            }
            return minimum;
        }

        return Minimum(true) - Minimum(false);
    }

    [Theory]
    [InlineData(0, 0x35)]
    [InlineData(1, 0x25)]
    [InlineData(2, 0xB5)]
    [InlineData(3, 0x95)]
    [InlineData(4, 0xC5)]
    [InlineData(5, 0xA5)]
    [InlineData(6, 0xA5)]
    [InlineData(7, 0xA5)]
    [InlineData(8, 0x35)]
    [InlineData(9, 0x25)]
    [InlineData(10, 0xB5)]
    [InlineData(11, 0x95)]
    [InlineData(12, 0xC5)]
    [InlineData(13, 0xA5)]
    [InlineData(14, 0xA5)]
    [InlineData(15, 0xA5)]
    public void LogicalPixelOperationsPreserveAdjacentPixels(int operation, int expected)
    {
        var vdp = new V9938();
        Register(vdp, 0, 6);
        vdp.Vram[0] = 0xA5;
        Register(vdp, 44, 3);
        Register(vdp, 46, (byte)(0x50 | operation));
        vdp.Advance(1000);

        Assert.Equal(expected, vdp.Vram[0]);
        Assert.Equal(0, vdp.Read(1) & 1);
    }

    [Theory]
    [InlineData(6, 0x50)]
    [InlineData(6, 0x70)]
    [InlineData(6, 0x80)]
    [InlineData(6, 0x90)]
    [InlineData(6, 0xC0)]
    [InlineData(6, 0xD0)]
    [InlineData(6, 0xE0)]
    [InlineData(14, 0x50)]
    [InlineData(14, 0x90)]
    [InlineData(14, 0xD0)]
    public void CommandsDoNotWriteBaseVramWhenExpansionIsSelected(byte mode, byte command)
    {
        var vdp = new V9938();
        Array.Fill(vdp.Vram, (byte)0xA5);
        Register(vdp, 0, mode);
        Register(vdp, 40, 8); Register(vdp, 42, 1);
        Register(vdp, 44, 0x37); Register(vdp, 45, 0x20);
        Register(vdp, 46, command);
        vdp.Advance(10000);
        Assert.Equal(0, vdp.Read(1) & 1);
        Assert.All(vdp.Vram, value => Assert.Equal(0xA5, value));
    }

    [Theory]
    [InlineData(6)]
    [InlineData(14)]
    public void CommandsReadAllOnesFromAbsentExpansionVram(byte mode)
    {
        var vdp = new V9938();
        Register(vdp, 0, mode);
        Register(vdp, 45, 0x10);
        Register(vdp, 46, 0x40); // POINT
        vdp.Advance(100);
        Assert.Equal(0xFF, Status(vdp, 7));

        Register(vdp, 36, 16); Register(vdp, 40, 1); Register(vdp, 42, 1);
        Register(vdp, 46, 0x90); // LMMM from expansion to base VRAM
        vdp.Advance(1000);
        Assert.Equal(mode == 6 ? 0xF0 : 0xFF, vdp.Vram[8]);
    }

    private static void Register(V9938 vdp, byte register, byte value)
    {
        vdp.Write(1, value);
        vdp.Write(1, (byte)(0x80 | register));
    }

    private static byte Status(V9938 vdp, byte register)
    {
        Register(vdp, 15, register);
        return vdp.Read(1);
    }

    [Theory]
    [InlineData(20, 7, 1)] // Plain character slot at 166.
    [InlineData(29, 7, 1)] // Slot at 220 needs two extra clocks of lookahead.
    public void CpuVramRespectsPlainAndLateCharacterSlots(int start, int before, int after)
    {
        var vdp = new V9938();
        Register(vdp, 0, 0); Register(vdp, 1, 0x40);
        vdp.Advance(start);
        vdp.Write(0, 0x42);
        vdp.Advance(before);
        Assert.Equal(0, vdp.Vram[0]);
        var state = vdp.CaptureState();
        var restored = new V9938();
        restored.RestoreState(state);
        vdp.Advance(after);
        restored.Advance(after);
        Assert.Equal(0x42, vdp.Vram[0]);
        Assert.Equal(0x42, restored.Vram[0]);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void BitmapSlotGridSwitchesBeforeTheVisibleLineBoundary(bool tall, bool pal)
    {
        static V9938 At(int line, int phase, bool tall, bool pal)
        {
            var vdp = new V9938();
            Register(vdp, 0, 6); Register(vdp, 1, 0x40);
            Register(vdp, 9, (byte)((tall ? 0x80 : 0) | (pal ? 2 : 0)));
            var state = vdp.CaptureState();
            vdp.RestoreState(state with { VramTiming = state.VramTiming! with { Line = line, Phase = phase, FrameLines = pal ? 313 : 262 } });
            return vdp;
        }

        int height = tall ? 212 : 192, lines = pal ? 313 : 262;
        foreach (var (line, phase, cycles) in new[] { (height - 1, 162, 10), (height, 162, 8), (lines - 1, 162, 10), (lines - 1, 156, 11) })
        {
            var vdp = At(line, phase, tall, pal);
            vdp.Write(0, 0x42);
            vdp.Advance(cycles - 1);
            Assert.Equal(0, vdp.Vram[0]);
            vdp.Advance(1);
            Assert.Equal(0x42, vdp.Vram[0]);
        }
    }

    [Theory]
    [InlineData(191)]
    [InlineData(192)]
    [InlineData(261)]
    public void VramGridBoundaryIsIndependentOfAdvanceBatchSize(int line)
    {
        var source = new V9938();
        Register(source, 0, 6); Register(source, 1, 0x40);
        var initial = source.CaptureState();
        source.RestoreState(initial with { VramTiming = initial.VramTiming! with { Line = line, Phase = 132 } });
        source.Write(0, 0x42);
        var stepped = new V9938();
        stepped.RestoreState(source.CaptureState());
        source.Advance(250);
        for (int i = 0; i < 250; i++) stepped.Advance(1);
        Assert.Equal(source.CaptureState().VramTiming, stepped.CaptureState().VramTiming);
        Assert.Equal(source.Vram, stepped.Vram);
    }

    [Theory]
    [InlineData(0, 0x40)]
    [InlineData(0, 0x00)]
    [InlineData(0, 0x50)]
    [InlineData(4, 0x50)]
    public void CommandClockHasNoBitmapPaddingAfterSwitchToCharacterOrText(int r0, int r1)
    {
        var vdp = new V9938();
        Register(vdp, 0, 6); Register(vdp, 1, 0x40);
        Register(vdp, 46, 0x80);
        Register(vdp, 0, (byte)r0); Register(vdp, 1, (byte)r1);
        var state = vdp.CaptureState();
        vdp.RestoreState(state with
        {
            Command = state.Command with { CycleRemainder = 100 },
            VramTiming = state.VramTiming! with { Phase = 1326, Line = 0 }
        });
        vdp.Advance(1);
        Assert.Equal(94, vdp.CaptureState().Command.CycleRemainder);
    }

    [Theory]
    [InlineData(6)]
    [InlineData(8)]
    [InlineData(10)]
    [InlineData(14)]
    public void CpuVramSkipsTightBitmapSlot(byte mode)
    {
        var vdp = new V9938();
        Register(vdp, 0, mode); Register(vdp, 1, 0x40); Register(vdp, 8, 2);
        vdp.Advance(24); // Clock 144; the request cannot use the tight slot at 188.
        vdp.Write(0, 0x42);
        vdp.Advance(10);
        Assert.Equal(0, vdp.Vram[0]);
        vdp.Advance(2); // Slot 214.
        Assert.Equal(0x42, vdp.Vram[0]);
    }

    [Theory]
    [InlineData(6, 0x21)]
    [InlineData(8, 0x21)]
    [InlineData(10, 0x10010)]
    [InlineData(14, 0x10010)]
    public void CpuVramAccessUsesBitmapBankMapping(byte mode, int physicalAddress)
    {
        var vdp = new V9938();
        Register(vdp, 0, mode); Register(vdp, 1, 0x40);
        vdp.Write(1, 0x21); vdp.Write(1, 0x40);
        vdp.Write(0, 0xA5);
        vdp.Advance(40);
        Assert.Equal(0xA5, vdp.Vram[physicalAddress]);
        vdp.Write(1, 0x21); vdp.Write(1, 0);
        vdp.Advance(40);
        Assert.Equal(0xA5, vdp.Read(0));
    }

    [Theory]
    [InlineData(0, 0x40)]
    [InlineData(0, 0x48)]
    [InlineData(2, 0x40)]
    [InlineData(4, 0x40)]
    public void CharacterDisplayUsesItsOwnVramSlots(byte register0, byte register1)
    {
        var vdp = new V9938();
        Register(vdp, 0, register0); Register(vdp, 1, register1);
        vdp.Write(0, 0x42);
        vdp.Advance(16);
        Assert.Equal(0, vdp.Vram[0]);
        vdp.Advance(1);
        Assert.Equal(0x42, vdp.Vram[0]);
    }

    [Fact]
    public void Text80BlinkAttributesUseOneBitPerCharacterAndTenBytesPerRow()
    {
        var vdp = new V9938();
        Register(vdp, 0, 4); Register(vdp, 1, 0x50);
        Register(vdp, 3, 0x47); Register(vdp, 4, 1);
        Register(vdp, 7, 0x20); Register(vdp, 12, 0x40); Register(vdp, 13, 0x10);
        vdp.Vram[88] = 1; vdp.Vram[89] = 1;
        vdp.Vram[0x808] = 0x80;
        vdp.Vram[0x100B] = 0x40;
        vdp.Scanline(0);
        var frame = new uint[V9938.FrameSize];
        vdp.RenderLine(frame, 8);
        int first = (24 + 8) * V9938.FrameWidth + 40 + 8 * 6;
        Assert.NotEqual(frame[first], frame[first + 6]);
        Register(vdp, 13, 0); vdp.Scanline(0);
        vdp.RenderLine(frame, 8);
        Assert.Equal(frame[first], frame[first + 6]);
    }

    [Fact]
    public void SearchLeavingTheScreenPreservesThePreviousBorderFlag()
    {
        var vdp = new V9938();
        Register(vdp, 0, 6);
        Register(vdp, 44, 1);
        vdp.Vram[0] = 0x10;
        Register(vdp, 46, 0x60);
        vdp.Advance(100);
        Assert.Equal(0x10, Status(vdp, 2) & 0x10);
        Register(vdp, 32, 255);
        Register(vdp, 46, 0x60);
        vdp.Advance(100);
        Assert.Equal(0x10, Status(vdp, 2) & 0x10);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LineUsesNxForTheMajorAxisInBothOrientations(bool majorY)
    {
        var vdp = new V9938();
        Register(vdp, 0, 6);
        Register(vdp, 40, 4); Register(vdp, 42, 2);
        Register(vdp, 44, 1); Register(vdp, 45, majorY ? (byte)1 : (byte)0);
        Register(vdp, 46, 0x70);
        vdp.Advance(10000);
        // Check the five pixels individually, with coordinates in screen 5.
        int[] xs = majorY ? [0, 1, 1, 2, 2] : [0, 1, 2, 3, 4];
        int[] ys = majorY ? [0, 1, 2, 3, 4] : [0, 1, 1, 2, 2];
        for (int i = 0; i < xs.Length; i++)
        {
            int packed = vdp.Vram[ys[i] * 128 + xs[i] / 2];
            Assert.Equal(1, (packed >> (xs[i] % 2 == 0 ? 4 : 0)) & 15);
        }
        Assert.Equal(0, Status(vdp, 2) & 1);
    }

    [Theory]
    [InlineData(0x90)]
    [InlineData(0xD0)]
    public void CopyClipsAtTheSourceRightEdge(byte command)
    {
        var vdp = new V9938();
        Register(vdp, 0, 6);
        vdp.Vram[127] = 0xAB;
        vdp.Vram[0] = 0x45;
        Register(vdp, 32, 254); Register(vdp, 36, 4);
        Register(vdp, 40, 4); Register(vdp, 42, 1); Register(vdp, 46, command);
        vdp.Advance(1000);
        Assert.Equal(0xAB, vdp.Vram[2]);
        Assert.Equal(0, vdp.Vram[3]);
        Assert.Equal(0, Status(vdp, 2) & 1);
    }

    [Theory]
    [InlineData(0x90)]
    [InlineData(0xD0)]
    [InlineData(0xE0)]
    public void ReverseCopyStopsAtTheSourceTopEdge(byte command)
    {
        var vdp = new V9938();
        Register(vdp, 0, 6);
        vdp.Vram[0] = 0xAB;
        vdp.Vram[2] = 0xAB;
        vdp.Vram[128] = 0xCD;
        Register(vdp, 36, 4); Register(vdp, 38, 2);
        Register(vdp, 40, 2); Register(vdp, 42, 3);
        Register(vdp, 45, 8); Register(vdp, 46, command);
        vdp.Advance(10000);
        int destination = 2 * 128 + 2;
        Assert.Equal(0xAB, vdp.Vram[destination]);
        Assert.Equal(0, vdp.Vram[128 + 2]);
        Assert.Equal(0, Status(vdp, 2) & 1);
    }

    [Fact]
    public void ExpandedSlotAndMapper_KeepSegmentsIndependentAcrossSnapshot()
    {
        var memory = new MsxMemory(new byte[0xC000], msx2: true, subRom: new byte[0x4000]);
        memory.PrimarySlots = 0xFF;
        memory.Write(0xFFFF, 0xAA);
        Assert.Equal(0x55, memory.Read(0xFFFF));
        memory.WriteMapper(1, 17);
        memory.Write(0x4000, 0x42);
        var state = memory.CaptureState();
        memory.WriteMapper(1, 18);
        Assert.Equal(0, memory.Read(0x4000));
        memory.RestoreState(state);
        Assert.Equal(0x42, memory.Read(0x4000));
        Assert.Equal(0xF1, memory.ReadMapper(1));
    }

    [Fact]
    public void Screen5_PaletteAndPackedPixelsRenderAtDoubledWidth()
    {
        var vdp = new V9938();
        Register(vdp, 0, 6);
        Register(vdp, 1, 0x40);
        Register(vdp, 8, 2);
        Register(vdp, 16, 1);
        vdp.Write(2, 0x70);
        vdp.Write(2, 0);
        vdp.Vram[0] = 0x10;
        var frame = new uint[V9938.FrameSize];
        vdp.RenderLine(frame, 0);
        int first = 24 * V9938.FrameWidth + 24;
        Assert.Equal(0xFFFF0000u, frame[first]);
        Assert.Equal(frame[first], frame[first + 1]);
        Assert.NotEqual(frame[first], frame[first + 2]);
    }

    [Fact]
    public void Screen7_PortAccessInterleavesBanks()
    {
        var vdp = new V9938();
        Register(vdp, 0, 10);
        vdp.Write(1, 0);
        vdp.Write(1, 0x40);
        vdp.Write(0, 0x12);
        vdp.Advance(20);
        vdp.Write(0, 0x34);
        vdp.Advance(20);
        Assert.Equal(0x12, vdp.Vram[0]);
        Assert.Equal(0x34, vdp.Vram[0x10000]);
    }

    [Fact]
    public void CpuVramRequestWinsTheSlotAndSurvivesAStateRestore()
    {
        var vdp = new V9938();
        Register(vdp, 0, 6);
        Register(vdp, 40, 2); Register(vdp, 42, 1);
        Register(vdp, 44, 0xAB);
        vdp.Write(1, 0); vdp.Write(1, 0x40);
        vdp.Write(0, 0x55);
        vdp.Advance(6);
        Register(vdp, 46, 0xC0);
        var state = vdp.CaptureState();
        vdp.Advance(1);
        Assert.Equal(0x55, vdp.Vram[0]);
        vdp.Advance(20);
        Assert.Equal(0xAB, vdp.Vram[0]);
        vdp.RestoreState(state);
        vdp.Advance(1);
        Assert.Equal(0x55, vdp.Vram[0]);
        vdp.Advance(20);
        Assert.Equal(0xAB, vdp.Vram[0]);
    }

    [Fact]
    public void DisplaySpritesDelayCpuVramUntilAnAvailableSlot()
    {
        var blank = new V9938();
        var active = new V9938();
        Register(blank, 0, 6);
        Register(active, 0, 6); Register(active, 1, 0x40);
        blank.Write(0, 0x42); active.Write(0, 0x42);
        blank.Advance(7); active.Advance(7);
        Assert.Equal(0x42, blank.Vram[0]);
        Assert.Equal(0, active.Vram[0]);
        active.Advance(9);
        Assert.Equal(0x42, active.Vram[0]);
    }

    [Fact]
    public void CpuVramPointerAdvancesWhenTheSlotIsServed()
    {
        V9938 vdp = new();
        Register(vdp, 0, 6);
        Register(vdp, 14, 1);
        vdp.Write(1, 0xFF); vdp.Write(1, 0x7F);
        vdp.Write(0, 0x42);
        Assert.Equal(0x7FFF, vdp.CaptureState().Address);
        Assert.Equal(1, vdp.Registers[14]);
        vdp.Advance(20);
        Assert.Equal(0x42, vdp.Vram[0x7FFF]);
        Assert.Equal(0x8000, vdp.CaptureState().Address);
        Assert.Equal(2, vdp.Registers[14]);
    }

    [Theory]
    [InlineData(7, false)]
    [InlineData(11, false)]
    [InlineData(17, true)]
    public void ConsecutiveCpuRequestsRespectTheRequestBuffer(int gap, bool accepted)
    {
        var vdp = new V9938();
        Register(vdp, 0, 0); Register(vdp, 1, 0x40);
        vdp.Advance(40); // Clock 240, first usable slot after registration is 316.
        vdp.Write(0, 0x11);
        vdp.Advance(gap);
        vdp.Write(0, 0x22);
        var restored = new V9938();
        restored.RestoreState(vdp.CaptureState());
        vdp.Advance(30); restored.Advance(30);
        Assert.Equal(0x11, vdp.Vram[0]);
        Assert.Equal(accepted ? 0x22 : 0, vdp.Vram[1]);
        Assert.Equal(vdp.Vram, restored.Vram);
        Assert.Equal(vdp.CaptureState().VramTiming, restored.CaptureState().VramTiming);
    }

    [Theory]
    [InlineData(false, 0xAB)]
    [InlineData(true, 0)]
    public void TightSlotCanBeStolenByADummyCpuRead(bool request, int expected)
    {
        var vdp = new V9938();
        Register(vdp, 0, 6); Register(vdp, 1, 0x40); Register(vdp, 8, 2);
        vdp.Advance(24); // Clock 144, registration at 167, tight slot at 188.
        if (request) vdp.Write(0, 0x55);
        vdp.Advance(7);
        Register(vdp, 40, 2); Register(vdp, 42, 1);
        Register(vdp, 44, 0xAB); Register(vdp, 46, 0xC0);
        var state = vdp.CaptureState();
        vdp.RestoreState(state with { Command = state.Command with { CycleRemainder = 0 } });
        vdp.Advance(1);
        Assert.Equal(expected, vdp.Vram[0]);
    }

    [Fact]
    public void LegacyModeWrapsWithinTheSelectedVramPage()
    {
        V9938 vdp = new();
        Register(vdp, 14, 1);
        vdp.Write(1, 0xFF); vdp.Write(1, 0x7F);
        vdp.Write(0, 0x42);
        vdp.Advance(20);
        Assert.Equal(0x42, vdp.Vram[0x7FFF]);
        Assert.Equal(0x4000, vdp.CaptureState().Address);
        Assert.Equal(1, vdp.Registers[14]);
    }

    [Fact]
    public void PendingCpuVramAccessUsesTheAddressAtTheSlot()
    {
        V9938 vdp = new();
        vdp.Write(0, 0x42);
        V9938 restored = new();
        restored.RestoreState(vdp.CaptureState());
        foreach (V9938 device in new[] { vdp, restored })
        {
            device.Write(1, 0x23); device.Write(1, 0x41);
            device.Advance(20);
            Assert.Equal(0, device.Vram[0]);
            Assert.Equal(0x42, device.Vram[0x123]);
            Assert.Equal(0x124, device.CaptureState().Address);
        }
    }

    [Fact]
    public void CommandCopiesTheByteReadBeforeAnInterveningCpuWrite()
    {
        var vdp = new V9938();
        Register(vdp, 0, 6);
        vdp.Vram[0] = 0x12;
        Register(vdp, 36, 2); Register(vdp, 40, 2); Register(vdp, 42, 1);
        Register(vdp, 46, 0xD0);
        vdp.Advance(20); // command source read
        var state = vdp.CaptureState();
        vdp.Write(1, 0); vdp.Write(1, 0x40); vdp.Write(0, 0x55);
        vdp.Advance(10);
        Assert.Equal(0x55, vdp.Vram[0]);
        Assert.Equal(0x12, vdp.Vram[1]);
        vdp.RestoreState(state);
        vdp.Advance(10);
        Assert.Equal(0x12, vdp.Vram[1]);
    }

    [Fact]
    public void Screen6_RendersFourPackedColorsAtNativeWidth()
    {
        var vdp = new V9938();
        Register(vdp, 0, 8);
        Register(vdp, 1, 0x40);
        Register(vdp, 8, 2);
        Register(vdp, 16, 1);
        vdp.Write(2, 0x70); vdp.Write(2, 0);
        vdp.Vram[0] = 0x40;
        var frame = new uint[V9938.FrameSize];
        vdp.RenderLine(frame, 0);
        int first = 24 * V9938.FrameWidth + 24;
        Assert.Equal(0xFFFF0000u, frame[first]);
        Assert.NotEqual(frame[first], frame[first + 1]);
    }

    [Fact]
    public void SpriteMode2_CombinesColorsOnTheSameLine()
    {
        var vdp = new V9938();
        Register(vdp, 0, 6);
        Register(vdp, 1, 0x40);
        Register(vdp, 5, 0x40);
        Register(vdp, 6, 0x20);
        vdp.Vram[0x2000] = 255;
        vdp.Vram[0x2004] = 255;
        vdp.Vram[0x2008] = 216;
        vdp.Vram[0x1E00] = 2;
        vdp.Vram[0x1E10] = 0x44;
        vdp.Vram[0x10000] = 0x80;
        var frame = new uint[V9938.FrameSize];
        vdp.RenderLine(frame, 0);
        int first = 24 * V9938.FrameWidth + 24;
        Assert.Equal(0xFFB62424u, frame[first]);
    }

    [Fact]
    public void VerticalAndLineInterrupts_AcknowledgeIndependently()
    {
        var vdp = new V9938();
        Register(vdp, 0, 0x10);
        Register(vdp, 1, 0x20);
        Register(vdp, 19, 3);
        vdp.Scanline(3);
        vdp.Scanline(192);
        Assert.True(vdp.IntPending);
        Assert.Equal(0x80, Status(vdp, 0) & 0x80);
        Assert.True(vdp.IntPending);
        Assert.Equal(1, Status(vdp, 1) & 1);
        Assert.False(vdp.IntPending);
    }

    [Fact]
    public void LogicalMoveToCpu_LeavesLastPixelReadyUntilRead()
    {
        var vdp = new V9938();
        Register(vdp, 0, 6);
        vdp.Vram[0] = 0xAB;
        Register(vdp, 40, 2); Register(vdp, 42, 1); Register(vdp, 46, 0xA0);
        vdp.Advance(20);
        Assert.Equal(0x81, Status(vdp, 2) & 0x81);
        Assert.Equal(0x0A, Status(vdp, 7));
        vdp.Advance(20);
        Assert.Equal(0x0B, Status(vdp, 7));
        Assert.Equal(0, Status(vdp, 2) & 0x81);
    }

    [Fact]
    public void MachineSnapshot_RoundTripsMapperAndRunningCommand()
    {
        var built = MsxMachine.Create(new byte[0xC000], msx2SubRom: new byte[0x4000]);
        var bus = Assert.IsType<MsxBus>(built.Machine.Bus);
        var vdp = bus.Vdp2!;
        bus.Out(0xA8, 0xFF);
        bus.Write(0xFFFF, 0xAA);
        bus.Out(0xFC, 12);
        bus.Write(0x0000, 0x77);
        Register(vdp, 0, 6);
        Register(vdp, 40, 4); Register(vdp, 42, 1);
        Register(vdp, 44, 0xAB); Register(vdp, 46, 0xC0);
        vdp.Advance(8);
        var state = new MsxSaveState(MsxSaveState.CurrentVersion, "cbios-msx2", 0, built.Machine.Cpu.Capture(),
            bus.Memory.CaptureState(), bus.Vdp.CaptureState(), bus.Ay.CaptureState(), bus.CaptureState(), vdp.CaptureState());
        var restored = MsxSaveState.Deserialize(state.Serialize());
        vdp.Advance(8);
        bus.Write(0, 0);
        bus.Memory.RestoreState(restored.Memory);
        vdp.RestoreState(restored.Vdp2!);
        bus.RestoreState(restored.Bus);
        vdp.Advance(40);
        Assert.Equal(0x77, bus.Read(0));
        Assert.Equal(0xAB, vdp.Vram[0]);
        Assert.Equal(0xAB, vdp.Vram[1]);
        Assert.Equal(0, Status(vdp, 2) & 1);
    }

    [Fact]
    public void HighSpeedMove_ResumesAndHonorsReverseOverlap()
    {
        var vdp = new V9938();
        Register(vdp, 0, 6);
        vdp.Vram[0] = 0x12; vdp.Vram[1] = 0x34; vdp.Vram[2] = 0x56;
        Register(vdp, 32, 3); Register(vdp, 36, 5);
        Register(vdp, 40, 4); Register(vdp, 42, 1);
        Register(vdp, 45, 4); Register(vdp, 46, 0xD0);
        Assert.Equal(1, Status(vdp, 2) & 1);
        vdp.Advance(10);
        var state = vdp.CaptureState();
        vdp.Advance(40);
        Assert.Equal(0x12, vdp.Vram[1]);
        Assert.Equal(0x34, vdp.Vram[2]);
        Assert.Equal(0, Status(vdp, 2) & 1);
        vdp.RestoreState(state);
        vdp.Advance(40);
        Assert.Equal(0x12, vdp.Vram[1]);
        Assert.Equal(0x34, vdp.Vram[2]);
    }

    [Fact]
    public void LogicalCpuTransfer_WaitsForEachColor()
    {
        var vdp = new V9938();
        Register(vdp, 0, 6);
        Register(vdp, 40, 2); Register(vdp, 42, 1);
        Register(vdp, 44, 5); Register(vdp, 46, 0xB0);
        vdp.Advance(20);
        Assert.Equal(0x81, Status(vdp, 2) & 0x81);
        vdp.Advance(1000);
        Assert.Equal(0x50, vdp.Vram[0]);
        Register(vdp, 44, 6);
        vdp.Advance(40);
        Assert.Equal(0x56, vdp.Vram[0]);
        Assert.Equal(0, Status(vdp, 2) & 1);
    }
}
