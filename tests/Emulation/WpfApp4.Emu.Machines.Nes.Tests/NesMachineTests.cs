using WpfApp4.Emu.Devices.Nes;

namespace WpfApp4.Emu.Machines.Nes.Tests;

public sealed class NesMachineTests
{
    /// <summary>iNES file, mapper 0, 16 KiB PRG: JMP $8000 loop, NMI handler at $8100 (INC $00; RTI).</summary>
    internal static byte[] NmiCounterRom()
    {
        var file = new byte[16 + (16 * 1024)];
        file[0] = (byte)'N';
        file[1] = (byte)'E';
        file[2] = (byte)'S';
        file[3] = 0x1A;
        file[4] = 1;
        int prg = 16;
        file[prg + 0] = 0x4C; // JMP $8000
        file[prg + 1] = 0x00;
        file[prg + 2] = 0x80;
        file[prg + 0x100] = 0xE6; // INC $00
        file[prg + 0x101] = 0x00;
        file[prg + 0x102] = 0x40; // RTI
        file[prg + 0x3FFA] = 0x00; // NMI $8100
        file[prg + 0x3FFB] = 0x81;
        file[prg + 0x3FFC] = 0x00; // RESET $8000
        file[prg + 0x3FFD] = 0x80;
        file[prg + 0x3FFE] = 0x00; // IRQ $8000
        file[prg + 0x3FFF] = 0x80;
        return file;
    }

    [Theory]
    [InlineData("nes-ntsc", 84, 21)]
    [InlineData("nes-pal", 112, 22)]
    public void Create_Starts_After_Seven_Cpu_Cycles_Of_Reset(string profileId, long clock, int ppuDot)
    {
        var profile = NesProfile.All.Single(p => p.Id == profileId);

        var machine = NesMachine.Create(profile, null);

        // 7 CPU cycles = 21 PPU dots on NTSC ("PPU:  0, 21 CYC:7" in nestest.log), 22 whole dots on PAL (22.4).
        Assert.Equal(clock, machine.Bus.MasterClock);
        Assert.Equal(clock, machine.Bus.Ppu.Clock);
        Assert.Equal(0, machine.Bus.Ppu.Scanline);
        Assert.Equal(ppuDot, machine.Bus.Ppu.Dot);
    }

    [Fact]
    public void Ppu_Nmi_Reaches_The_Cpu_Once_Per_Frame()
    {
        var machine = NesMachine.Create(NesProfile.All[0], NmiCounterRom());
        long warmup = (long)NesRegionTiming.Ntsc.WarmupCpuCycles * NesRegionTiming.Ntsc.CpuDivisor;
        while (machine.Bus.MasterClock < warmup + 100)
        {
            machine.Cpu.Step();
        }

        machine.Bus.Write(0x2000, 0x80);
        long end = machine.Bus.MasterClock + (5 * NesRegionTiming.Ntsc.MasterClocksPerFrame);
        while (machine.Bus.MasterClock < end)
        {
            machine.Cpu.Step();
        }

        // Five frames after enabling: five NMIs (one frame may be partial, hence the margin on the low side only).
        Assert.InRange(machine.Bus.Ram[0], 4, 6);
        Assert.Equal(machine.Bus.Ppu.NmiLine, machine.Cpu.NmiLine);
    }

    [Fact]
    public void Peek_Reads_Ram_And_Cartridge_Without_A_Cycle()
    {
        var machine = NesMachine.Create(NesProfile.All[0], NmiCounterRom());
        machine.Bus.Ram[5] = 0x9C;
        long clock = machine.Bus.MasterClock;

        Assert.Equal(0x9C, machine.Bus.Peek(0x0005));
        Assert.Equal(0x4C, machine.Bus.Peek(0x8000));
        Assert.Equal(0x4C, machine.Bus.Peek(0xC000)); // 16 KiB mirrored
        Assert.Equal(0, machine.Bus.Peek(0x2002));
        Assert.Equal(clock, machine.Bus.MasterClock);
    }

    // ---- Frame control, empty slot, buttons, reset (task 13) ----

    /// <summary>
    /// iNES file, NROM, 16 KiB PRG, CHR-RAM, 8 KiB PRG-RAM, built to touch every piece of state: it loads a palette, CHR-RAM and a
    /// nametable in forced blank, fills OAM, starts all five sound channels (the DMC loops over ROM data), switches rendering and
    /// NMI on, and then polls the pad and counts in PRG-RAM. The NMI handler does an OAM DMA, writes one nametable byte and scrolls.
    /// </summary>
    internal static byte[] StateTestRom(bool battery = false)
    {
        var file = new byte[16 + (16 * 1024)];
        file[0] = (byte)'N';
        file[1] = (byte)'E';
        file[2] = (byte)'S';
        file[3] = 0x1A;
        file[4] = 1;
        file[6] = battery ? (byte)0x02 : (byte)0;
        int prg = 16;

        // Sample data for the DMC at $C800 and noise for the rest of the PRG.
        uint seed = 12345;
        for (int i = 0x200; i < 0x3FFA; i++)
        {
            seed = (seed * 1664525) + 1013904223;
            file[prg + i] = (byte)(seed >> 24);
        }

        void Put(int address, params int[] code)
        {
            for (int i = 0; i < code.Length; i++)
            {
                file[prg + address - 0x8000 + i] = (byte)code[i];
            }
        }

        Put(0x8000,
            0x78, 0xD8, 0xA2, 0x00, 0x8E, 0x00, 0x20, 0x8E, 0x01, 0x20, // SEI CLD LDX #0 STX $2000 STX $2001
            0x2C, 0x02, 0x20, 0x10, 0xFB, // BIT $2002 BPL (wait for vblank)
            0x2C, 0x02, 0x20, 0x10, 0xFB, // and again
            0xA9, 0x3F, 0x8D, 0x06, 0x20, 0xA9, 0x00, 0x8D, 0x06, 0x20, // PPUADDR $3F00
            0xA2, 0x00, 0x8A, 0x8D, 0x07, 0x20, 0xE8, 0xE0, 0x20, 0xD0, 0xF7, // palette 0..31
            0xA9, 0x00, 0x8D, 0x06, 0x20, 0x8D, 0x06, 0x20, // PPUADDR $0000
            0xA0, 0x10, 0xA2, 0x00, 0x18, 0x69, 0x35, 0x8D, 0x07, 0x20, 0xCA, 0xD0, 0xF7, 0x88, 0xD0, 0xF4, // 4 KiB CHR-RAM (the pattern table at $0000 serves background and sprites)
            0xA9, 0x20, 0x8D, 0x06, 0x20, 0xA9, 0x00, 0x8D, 0x06, 0x20, // PPUADDR $2000
            0xA0, 0x08, 0xA2, 0x00, 0x8A, 0x8D, 0x07, 0x20, 0xE8, 0xD0, 0xF9, 0x88, 0xD0, 0xF6, // 2 KiB nametable
            0xA2, 0x00, 0x8A, 0x9D, 0x00, 0x02, 0xE8, 0xD0, 0xF9, // OAM page $0200
            0xA9, 0x1F, 0x8D, 0x15, 0x40, // $4015: all channels
            0xA9, 0x9F, 0x8D, 0x00, 0x40, 0xA9, 0x60, 0x8D, 0x02, 0x40, 0xA9, 0x08, 0x8D, 0x03, 0x40, // pulse 1
            0xA9, 0xFF, 0x8D, 0x08, 0x40, 0xA9, 0x40, 0x8D, 0x0A, 0x40, 0xA9, 0x08, 0x8D, 0x0B, 0x40, // triangle
            0xA9, 0x3F, 0x8D, 0x0C, 0x40, 0xA9, 0x05, 0x8D, 0x0E, 0x40, 0xA9, 0x08, 0x8D, 0x0F, 0x40, // noise
            0xA9, 0x4F, 0x8D, 0x10, 0x40, 0xA9, 0x20, 0x8D, 0x12, 0x40, 0xA9, 0x10, 0x8D, 0x13, 0x40, // DMC: loop, $C800, 257 bytes
            0xA9, 0x1F, 0x8D, 0x15, 0x40, // start it
            0xA9, 0x1E, 0x8D, 0x01, 0x20, 0xA9, 0x80, 0x8D, 0x00, 0x20, // rendering and NMI on
            0xA9, 0x01, 0x8D, 0x16, 0x40, 0xA9, 0x00, 0x8D, 0x16, 0x40, 0xAD, 0x16, 0x40, 0xAD, 0x16, 0x40, 0x85, 0x11, // pad (main at $80B2)
            0xEE, 0x00, 0x60, 0xE6, 0x10, 0x4C, 0xB2, 0x80); // INC $6000, INC $10, JMP main
        Put(0x8100,
            0xE6, 0x00, 0xA9, 0x02, 0x8D, 0x14, 0x40, // INC $00, OAM DMA from $0200
            0xA9, 0x21, 0x8D, 0x06, 0x20, 0xA5, 0x00, 0x8D, 0x06, 0x20, 0xA5, 0x10, 0x8D, 0x07, 0x20, // one nametable byte
            0xA5, 0x00, 0x8D, 0x05, 0x20, 0xA5, 0x10, 0x29, 0x3F, 0x8D, 0x05, 0x20, // scroll
            0xA9, 0x80, 0x8D, 0x00, 0x20, 0x40);
        Put(0x8130, 0x40); // IRQ: RTI
        file[prg + 0x3FFA] = 0x00; // NMI $8100
        file[prg + 0x3FFB] = 0x81;
        file[prg + 0x3FFC] = 0x00; // RESET $8000
        file[prg + 0x3FFD] = 0x80;
        file[prg + 0x3FFE] = 0x30; // IRQ $8130
        file[prg + 0x3FFF] = 0x81;
        return file;
    }

    private static NesProfile Profile(string id) => NesProfile.All.Single(p => p.Id == id);

    private static long PpuDots(NesMachine machine) =>
        (machine.Bus.Ppu.FrameCount * machine.Profile.Timing.DotsPerFrame) + (machine.Bus.Ppu.Scanline * 341L) + machine.Bus.Ppu.Dot;

    [Theory]
    [InlineData("nes-ntsc")]
    [InlineData("nes-pal")]
    public void StepFrame_Advances_The_Frame_Count_By_Exactly_One(string profileId)
    {
        var machine = NesMachine.Create(Profile(profileId), NmiCounterRom());

        for (int frame = 1; frame <= 5; frame++)
        {
            machine.StepFrame();
            Assert.Equal(frame, machine.Bus.Ppu.FrameCount);
            Assert.Equal(frame, machine.FrameVersion);
            Assert.Equal(0, machine.Bus.Ppu.Scanline); // ends on the frame boundary, at the first dot of the next frame
        }
    }

    [Theory]
    [InlineData("nes-ntsc", 3.0)]
    [InlineData("nes-pal", 3.2)]
    public void StepFrame_Runs_The_Ppu_At_The_Region_Ratio_To_The_Cpu(string profileId, double dotsPerCpuCycle)
    {
        // A frame ends on an instruction boundary, so single frames vary by a few cycles; sixty frames settle the ratio
        // (NTSC 29780.5 CPU cycles per frame, PAL 33247.5). The PPU counts its own dots and the APU its own CPU cycles.
        var machine = NesMachine.Create(Profile(profileId), NmiCounterRom());
        machine.StepFrame();
        long dots0 = PpuDots(machine);
        long cycles0 = machine.Bus.Apu.CycleCount;

        for (int i = 0; i < 60; i++)
        {
            machine.StepFrame();
        }

        long dots = PpuDots(machine) - dots0;
        long cycles = machine.Bus.Apu.CycleCount - cycles0;
        Assert.InRange(Math.Abs(dots - (cycles * dotsPerCpuCycle)) / dots, 0, 0.001);
    }

    [Fact]
    public void StepFrame_Completes_When_The_Cpu_Is_Jammed()
    {
        var rom = NmiCounterRom();
        rom[16] = 0x02; // KIL at $8000
        var machine = NesMachine.Create(Profile("nes-ntsc"), rom);

        machine.StepFrame();
        machine.StepFrame();

        Assert.True(machine.Cpu.Halted);
        Assert.Equal(2, machine.Bus.Ppu.FrameCount);
    }

    [Fact]
    public void Frame_Is_Copied_As_256_By_240_Argb_With_The_Frame_Version()
    {
        var machine = NesMachine.Create(Profile("nes-ntsc"), StateTestRom());
        for (int i = 0; i < 14; i++)
        {
            machine.StepFrame();
        }

        var argb = new uint[256 * 240];
        long version = machine.CopyFrameTo(argb);

        Assert.Equal((256, 240), machine.FrameSize);
        Assert.Equal(14, version);
        Assert.Equal(8.0 / 7.0, NesMachine.PixelAspectRatio, 12);
        Assert.All(argb, pixel => Assert.Equal(0xFF000000u, pixel & 0xFF000000u));
        Assert.True(argb.Distinct().Count() > 4, "the test ROM draws a textured picture");
        Assert.Throws<ArgumentException>(() => machine.CopyFrameTo(new uint[10]));
    }

    [Fact]
    public void Create_Without_A_Cartridge_Reads_Open_Bus_Not_Zeros()
    {
        var machine = NesMachine.Create(NesProfile.All[0], null);
        machine.Bus.Ram[0x10] = 0xA7;
        machine.Bus.Read(0x0010);

        // An empty slot drives nothing: PRG space, the reset vector included, returns what was last on the bus.
        Assert.Equal(0xA7, machine.Bus.Read(0x8000));
        Assert.Equal(0xA7, machine.Bus.Read(0xFFFC));
        Assert.Equal(0xA7, machine.Bus.Read(0x6000));
        Assert.Equal(0, machine.Bus.Peek(0x8000));
        machine.Bus.Write(0x8000, 0x12); // nothing listens
        Assert.Equal(0x12, machine.Bus.Read(0x8000)); // the write left $12 on the bus
    }

    [Fact]
    public void SetButtons_Reaches_The_Pad_Of_That_Port()
    {
        var machine = NesMachine.Create(NesProfile.All[0], NmiCounterRom());

        machine.SetButtons(1, 0b1000_0101); // A, Select, Right
        machine.SetButtons(2, 0b0001_0010); // B, Up

        Assert.Equal(0b1000_0101, machine.Bus.Pads[0].Buttons);
        Assert.Equal(0b0001_0010, machine.Bus.Pads[1].Buttons);
        machine.Bus.Write(0x4016, 1);
        machine.Bus.Read(0x0000); // allow the APU output phase to expose the strobe
        machine.Bus.Write(0x4016, 0);
        machine.Bus.Read(0x0000); // allow the falling edge to reach both pads
        var report1 = new List<int>();
        var report2 = new List<int>();
        for (int i = 0; i < 8; i++)
        {
            report1.Add(machine.Bus.Read(0x4016) & 1);
            report2.Add(machine.Bus.Read(0x4017) & 1);
        }

        Assert.Equal([1, 0, 1, 0, 0, 0, 0, 1], report1); // A B Select Start Up Down Left Right
        Assert.Equal([0, 1, 0, 0, 1, 0, 0, 0], report2);
        Assert.Throws<ArgumentOutOfRangeException>(() => machine.SetButtons(0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => machine.SetButtons(3, 1));
    }

    [Theory]
    [InlineData("nes-ntsc")]
    [InlineData("nes-pal")]
    public void Reset_Direct_Keeps_Ram_Clears_Ppu_Control_And_Takes_Three_Off_Sp(string profileId)
    {
        var profile = Profile(profileId);
        var machine = NesMachine.Create(profile, NmiCounterRom());
        for (int i = 0; i < 4; i++)
        {
            machine.StepFrame();
        }

        machine.Bus.Write(0x2000, 0x80);
        machine.Bus.Ram[0x0700] = 0x5C;
        machine.Cpu.SetRegister("SP", 0xB0);
        machine.Cpu.SetRegister("PC", 0x8002);
        long clock = machine.Bus.MasterClock;
        long cycles = machine.Bus.Apu.CycleCount;

        machine.Reset();

        Assert.Equal(0x5C, machine.Bus.Ram[0x0700]); // RAM survives the button
        Assert.Equal(0x8000u, machine.Cpu.ProgramCounter); // reset vector
        Assert.Equal(0xADL, machine.Cpu.GetRegister("SP")); // $B0 - 3
        Assert.False(machine.Bus.Ppu.NmiEnabled); // PPUCTRL clears on reset
        Assert.Equal(7, machine.Bus.Apu.CycleCount - cycles); // the 7-cycle reset sequence ran on the bus clock
        Assert.Equal(clock + (7L * profile.Timing.CpuDivisor), machine.Bus.MasterClock);
        Assert.Equal(machine.Bus.MasterClock, machine.Bus.Ppu.Clock);

        // And the program runs again from the start (the loop at $8000).
        machine.StepFrame();
        machine.StepFrame();
        Assert.Equal(0x8000u, machine.Cpu.ProgramCounter);
        Assert.False(machine.Cpu.Halted);
    }

    [Fact]
    public void PowerCycle_Resets_Ram_And_Reset_Keeps_Ram()
    {
        var machine = NesMachine.Create(NesProfile.All[0], StateTestRom());
        for (int i = 0; i < 14; i++)
        {
            machine.StepFrame();
        }

        Assert.NotEqual(0, machine.Bus.Ram[0x00]); // the program has been counting NMIs
        byte counter = machine.Bus.Ram[0x00];
        machine.SetButtons(1, 0xFF);

        machine.Reset();
        Assert.Equal(counter, machine.Bus.Ram[0x00]); // the button leaves RAM alone

        machine.PowerCycle();

        Assert.All(machine.Bus.Ram, value => Assert.Equal(0, value));
        Assert.Equal(0, machine.Bus.Ppu.FrameCount);
        Assert.Equal(0xFDL, machine.Cpu.GetRegister("SP")); // power up, not reset: $FD
        Assert.Equal(0x8000u, machine.Cpu.ProgramCounter);
        Assert.Equal(0xFF, machine.Bus.Pads[0].Buttons); // a held button stays held
        Assert.Equal(7L * NesRegionTiming.Ntsc.CpuDivisor, machine.Bus.MasterClock);
        Assert.Equal(0, machine.Audio.ReadSamples(new short[10])); // the audio buffer starts empty again

        // Starting over is the same run as a new console.
        var fresh = NesMachine.Create(NesProfile.All[0], StateTestRom());
        fresh.SetButtons(1, 0xFF);
        for (int i = 0; i < 5; i++)
        {
            machine.StepFrame();
            fresh.StepFrame();
        }

        Assert.Equal(fresh.Bus.Ram, machine.Bus.Ram);
        Assert.Equal(FrameHash(fresh), FrameHash(machine));
    }

    [Fact]
    public void PowerCycle_Keeps_Battery_Backed_Ram_And_Clears_Plain_Ram()
    {
        var machine = NesMachine.Create(NesProfile.All[0], StateTestRom(battery: true));
        machine.Bus.Write(0x6123, 0x77);
        machine.Bus.Write(0x0123, 0x66);

        machine.PowerCycle();

        Assert.Equal(0x77, machine.Bus.Read(0x6123));
        Assert.Equal(0, machine.Bus.Ram[0x0123]);
    }

    // ---- Snapshot (task 13) ----

    private static ulong Fnv(ulong hash, ReadOnlySpan<byte> bytes)
    {
        foreach (byte value in bytes)
        {
            hash = (hash ^ value) * 0x100000001B3UL;
        }

        return hash;
    }

    private static ulong FrameHash(NesMachine machine)
    {
        var argb = new uint[256 * 240];
        machine.CopyFrameTo(argb);
        return Fnv(0xCBF29CE484222325UL, System.Runtime.InteropServices.MemoryMarshal.AsBytes<uint>(argb));
    }

    /// <summary>Hash of the next frames: the picture and the sound after each, plus the whole RAM and the CPU registers at the end.</summary>
    private static ulong[] RunFrames(NesMachine machine, int frames)
    {
        var hashes = new List<ulong>();
        var audio = new short[44_100];
        for (int i = 0; i < frames; i++)
        {
            machine.StepFrame();
            int count = machine.Audio.ReadSamples(audio);
            hashes.Add(FrameHash(machine));
            hashes.Add(Fnv(0xCBF29CE484222325UL, System.Runtime.InteropServices.MemoryMarshal.AsBytes<short>(audio.AsSpan(0, count))));
            hashes.Add((ulong)count);
        }

        ulong tail = Fnv(0xCBF29CE484222325UL, machine.Bus.Ram);
        tail = (tail * 31) + (ulong)machine.Cpu.ProgramCounter;
        tail = (tail * 31) + (ulong)machine.Cpu.GetRegister("A");
        tail = (tail * 31) + (ulong)machine.Cpu.GetRegister("SP");
        tail = (tail * 31) + (ulong)machine.Bus.MasterClock;
        tail = (tail * 31) + (ulong)machine.Bus.Dma.StolenCycles;
        hashes.Add(tail);
        return [.. hashes];
    }

    private static void RunInstructions(NesMachine machine, int count)
    {
        for (int i = 0; i < count; i++)
        {
            machine.Cpu.Step();
        }
    }

    /// <summary>A machine part way through its fifth frame, pads held, with a DMC fetch loop, OAM DMA and nametable writes in progress.</summary>
    private static NesMachine MidFrameMachine(string profileId, int instructions = 3_000)
    {
        var machine = NesMachine.Create(Profile(profileId), StateTestRom());
        machine.SetButtons(1, 0b0101_0011);
        machine.SetButtons(2, 0b1010_0100);
        for (int i = 0; i < 14; i++)
        {
            machine.StepFrame();
        }

        Assert.NotEqual(0, machine.Bus.Ram[0x00]); // past the setup code: rendering, NMI and the DMC are running
        RunInstructions(machine, instructions);
        return machine;
    }

    [Theory]
    [InlineData("nes-ntsc", 1_200)]
    [InlineData("nes-ntsc", 3_000)]
    [InlineData("nes-ntsc", 6_000)]
    [InlineData("nes-pal", 3_000)]
    public void Capture_Restore_Mid_Frame_Continues_Identically(string profileId, int instructions)
    {
        var machine = MidFrameMachine(profileId, instructions);
        var snapshot = machine.Capture();
        Assert.InRange(machine.Bus.Ppu.Scanline, 1, machine.Profile.Timing.Scanlines - 2);

        ulong[] expected = RunFrames(machine, 3);

        // The same machine rewound ...
        machine.Restore(snapshot);
        Assert.Equal(expected, RunFrames(machine, 3));

        // ... and a different one, which has had its own past and is brought to the captured moment.
        var other = NesMachine.Create(Profile(profileId), StateTestRom());
        for (int i = 0; i < 9; i++)
        {
            other.StepFrame();
        }

        other.Restore(snapshot);
        Assert.Equal(expected, RunFrames(other, 3));
    }

    [Fact]
    public void Capture_Restore_Inside_The_Nmi_Handler_Continues_Identically()
    {
        var machine = MidFrameMachine("nes-ntsc");
        int guard = 0;
        while (machine.Cpu.ProgramCounter != 0x810C)
        {
            machine.Cpu.Step(); // into the handler, after its OAM DMA, between the two $2006 writes
            Assert.True(++guard < 100_000, "the NMI handler was never reached");
        }

        Assert.True(machine.Bus.Ppu.WriteToggle); // the first $2006 write is done
        var snapshot = machine.Capture();
        ulong[] expected = RunFrames(machine, 3);

        var other = NesMachine.Create(NesProfile.All[0], StateTestRom());
        other.StepFrame();
        other.Restore(snapshot);

        Assert.Equal(expected, RunFrames(other, 3));
    }

    [Fact]
    public void Capture_Restore_Mid_Oam_Dma_Continues_Identically()
    {
        var machine = MidFrameMachine("nes-ntsc");
        // A $4014 write has happened and the transfer waits for the CPU's next read cycle; a DMC fetch may be pending too.
        machine.Bus.Write(0x4014, 0x02);
        Assert.True(machine.Bus.Dma.OamPending);
        var snapshot = machine.Capture();
        long stolen = machine.Bus.Dma.StolenCycles;

        ulong[] expected = RunFrames(machine, 3);
        Assert.True(machine.Bus.Dma.StolenCycles > stolen + 512); // the pending transfer did run

        var other = NesMachine.Create(NesProfile.All[0], StateTestRom());
        for (int i = 0; i < 3; i++)
        {
            other.StepFrame();
        }

        other.Restore(snapshot);
        Assert.True(other.Bus.Dma.OamPending);
        Assert.Equal(expected, RunFrames(other, 3));
        Assert.Equal(machine.Bus.Dma.StolenCycles, other.Bus.Dma.StolenCycles);
        Assert.Equal(machine.Bus.Dma.OamTransfers, other.Bus.Dma.OamTransfers);
        Assert.Equal(machine.Bus.Dma.DmcFetches, other.Bus.Dma.DmcFetches);
    }

    [Fact]
    public void Capture_Restore_Mid_Oam_Dma_With_A_Dmc_Request_Waiting_Continues_Identically()
    {
        var machine = MidFrameMachine("nes-ntsc");
        // Walk to an instruction boundary where the DMC has asked for a sample byte that the bus has not fetched yet.
        int guard = 0;
        while (!machine.Bus.Apu.DmcDmaPending)
        {
            machine.Cpu.Step();
            Assert.True(++guard < 200_000, "the DMC never had a request waiting between two instructions");
        }

        machine.Bus.Write(0x4014, 0x02); // and an OAM transfer is pending as well
        Assert.True(machine.Bus.Dma.OamPending);
        Assert.True(machine.Bus.Apu.DmcDmaPending);
        var snapshot = machine.Capture();
        long fetches = machine.Bus.Dma.DmcFetches;

        ulong[] expected = RunFrames(machine, 3);
        Assert.True(machine.Bus.Dma.DmcFetches > fetches);

        var other = NesMachine.Create(NesProfile.All[0], StateTestRom());
        for (int i = 0; i < 3; i++)
        {
            other.StepFrame();
        }

        other.Restore(snapshot);
        Assert.True(other.Bus.Dma.OamPending);
        Assert.True(other.Bus.Apu.DmcDmaPending);
        Assert.Equal(expected, RunFrames(other, 3));
        Assert.Equal(machine.Bus.Dma.StolenCycles, other.Bus.Dma.StolenCycles);
        Assert.Equal(machine.Bus.Dma.DmcFetches, other.Bus.Dma.DmcFetches);
    }

    [Fact]
    public void Restore_Brings_Back_Every_Field_Of_The_Machine()
    {
        // Compares the whole object graph (devices, channels, mapper RAM, CPU engine, resampler) of the captured machine with
        // another one that lived a different life and was then restored: a field the snapshot forgets shows up by its path.
        var source = MidFrameMachine("nes-ntsc");
        source.Bus.Write(0x4014, 0x02); // a DMA is pending in the snapshot
        var snapshot = source.Capture();

        var other = NesMachine.Create(NesProfile.All[0], StateTestRom());
        other.SetButtons(1, 0xF0);
        other.SetButtons(2, 0x0F);
        for (int i = 0; i < 7; i++)
        {
            other.StepFrame();
        }

        RunInstructions(other, 3_000);
        other.Restore(snapshot);

        _ = source.Cpu.Registers; // the debugger's register copy refreshes on demand; refresh both before comparing
        _ = other.Cpu.Registers;
        var differences = new List<string>();
        MachineGraphComparer.Compare(source, other, differences);

        Assert.True(differences.Count == 0, string.Join(Environment.NewLine, differences));
    }

    [Fact]
    public void Restore_Rejects_A_Snapshot_Of_Another_Profile_Or_Cartridge()
    {
        var ntsc = NesMachine.Create(Profile("nes-ntsc"), StateTestRom());
        var pal = NesMachine.Create(Profile("nes-pal"), StateTestRom());
        var otherMapper = NesMachine.Create(Profile("nes-ntsc"), null);

        Assert.Throws<ArgumentException>(() => pal.Restore(ntsc.Capture()));
        Assert.Throws<ArgumentException>(() => ntsc.Restore(otherMapper.Capture()));
        Assert.Throws<ArgumentNullException>(() => ntsc.Restore(null!));
    }
}
