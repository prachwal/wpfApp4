using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Machines.Zx81;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Zx81.Tests;

/// <summary>Shared helpers: hand-built ROMs, machine construction and the local ROM probe
/// (skipping, not failing, when the user's machine has no zx81.rom on disk).</summary>
internal static class Zx81TestMachine
{
    public const string RomFileName = "zx81.rom";

    public static byte[] MakeRom(int size = Zx81Bus.RomSize)
    {
        var rom = new byte[size];
        for (int i = 0; i < size; i++)
        {
            rom[i] = (byte)i;
        }

        return rom;
    }

    /// <summary>Enables the NMI generator (OUT ($FE),A) and halts; the NMI handler at 0x0066 counts
    /// lines into the RAM word at 0x4000. Every 207 T the pump fires one NMI, so the counter and the
    /// pump track each other.</summary>
    public static byte[] NmiLoopRom()
    {
        var rom = new byte[Zx81Bus.RomSize];
        rom[0x0000] = 0xD3; // OUT ($FE),A — A0 clear: enable the NMI generator
        rom[0x0001] = 0xFE;
        rom[0x0002] = 0x76; // HALT — the border routine sleeps until each NMI
        rom[0x0003] = 0x18; // JR -3: back to the HALT at 0x0002
        rom[0x0004] = 0xFD;
        rom[0x0066] = 0xF5; // NMI handler: PUSH AF
        rom[0x0067] = 0x3A; // LD A,(0x4000)
        rom[0x0068] = 0x00;
        rom[0x0069] = 0x40;
        rom[0x006A] = 0x3C; // INC A
        rom[0x006B] = 0x32; // LD (0x4000),A
        rom[0x006C] = 0x00;
        rom[0x006D] = 0x40;
        rom[0x006E] = 0xF1; // POP AF
        rom[0x006F] = 0xED; // RETN
        rom[0x0070] = 0x45;
        return rom;
    }

    /// <summary>EI → HALT → jump back, with an IM 1 handler at 0x38 that counts into 0x4000.
    /// The R register wraps every 128 M1 fetches (512 T while halted), so each wrap costs one
    /// pumped interrupt, and the flush/counter track the wraps.</summary>
    public static byte[] IntLoopRom()
    {
        var rom = new byte[Zx81Bus.RomSize];
        rom[0x0000] = 0xFB; // EI
        rom[0x0001] = 0x76; // HALT
        rom[0x0002] = 0x18; // JR -3: back to the HALT at 0x0001
        rom[0x0003] = 0xFD;
        rom[0x0038] = 0xF5; // IM 1 handler: PUSH AF
        rom[0x0039] = 0x3A; // LD A,(0x4000)
        rom[0x003A] = 0x00;
        rom[0x003B] = 0x40;
        rom[0x003C] = 0x3C; // INC A
        rom[0x003D] = 0x32; // LD (0x4000),A
        rom[0x003E] = 0x00;
        rom[0x003F] = 0x40;
        rom[0x0040] = 0xF1; // POP AF
        rom[0x0041] = 0xFB; // EI: the acceptance cleared IFF1; the loop must re-arm it
        rom[0x0042] = 0xC9; // RET
        return rom;
    }

    public static Zx81Bus Bus(BuiltMachine built) => (Zx81Bus)built.Machine.Bus;

    public static CpuZ80 Cpu(BuiltMachine built) => Bus(built).Cpu!;
}

/// <summary>Skipped unless the user has put the ROM in the ignored <c>roms/zx81</c> folder.</summary>
public sealed class LocalZx81FactAttribute : FactAttribute
{
    public LocalZx81FactAttribute()
    {
        if (LocalZx81Rom.Find() is null)
        {
            Skip = "Local file required: roms/zx81/zx81.rom";
        }
    }
}

internal static class LocalZx81Rom
{
    public static string? Find()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, "roms", "zx81", Zx81TestMachine.RomFileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}

public sealed class Zx81MachineTests
{
    [Fact]
    public void Create_RejectsWrongRomSize()
    {
        Assert.Throws<ArgumentException>(() => Zx81Machine.Create(new byte[4096]));
        Assert.Throws<ArgumentNullException>(() => Zx81Machine.Create(null!));
    }

    [Fact]
    public void Reset_LoadsRomAtZeroAndZeroesRam()
    {
        byte[] rom = Zx81TestMachine.MakeRom();
        BuiltMachine built = Zx81Machine.Create(rom);
        Zx81Bus bus = Zx81TestMachine.Bus(built);

        Assert.Equal(rom[0], bus.Read(0x0000));
        Assert.Equal(rom[0x1FFF], bus.Read(0x1FFF));
        Assert.Equal(0, bus.Read(Zx81Bus.RamStart));
        Assert.Equal(0, bus.Read(Zx81Bus.RamStart + Zx81Bus.RamSize - 1));
        // Unpopulated between the 8 KB ROM and RAM: reads float high, as on real hardware.
        Assert.Equal(0xFF, bus.Read(0x2000));
        Assert.Equal(0u, built.Machine.Cpu.ProgramCounter);
    }

    [Fact]
    public void Mirror_RamCheckProbe_WrapsOntoTheSameKilobyte()
    {
        // The boot ROM's RAM-CHECK sizes the RAM by probing from a high address downward and
        // reading back what the fill phase wrote — the wraparound must alias onto the physical
        // 1 KB, at every mirror, for every access (without it RAMTOP lands in phantom RAM).
        BuiltMachine built = Zx81Machine.Create(Zx81TestMachine.MakeRom());
        Zx81Bus bus = Zx81TestMachine.Bus(built);

        bus.Write(0xFFFF, 0xA5); // written through the topmost mirror...
        Assert.Equal(0xA5, bus.Read(Zx81Bus.RamStart | 0x3FF)); // ...read at the physical kilobyte
        Assert.Equal(0xA5, bus.Read(0x8000 | 0x3FF));
        Assert.Equal(0xA5, bus.Read(0xC000 | 0x3FF));

        bus.Write(0x7E42, 0x5A); // a write through a mid-range mirror...
        for (uint address = Zx81Bus.RamStart + 0x242; address < 0x10000; address += Zx81Bus.RamSize)
        {
            Assert.Equal(0x5A, bus.Read(address)); // ...visible at every physical mirror
        }

        // A mirror write cannot leak below the RAM start; just below it the ROM pattern still reads.
        Assert.Equal(0, bus.Read(Zx81Bus.RamStart + 0x242 - 1));
        Assert.Equal(0xFF, bus.Read(0x4000 - 1));
    }

    [Fact]
    public void DisplayByteFetch_NopsTheFetch_AndRestoresRamAndMirrors()
    {
        BuiltMachine built = Zx81Machine.Create(Zx81TestMachine.MakeRom());
        Zx81Bus bus = Zx81TestMachine.Bus(built);
        bus.Write(0x4000, 0x26); // bit 6 clear: display data

        bus.BeforeOpcodeFetch(0xC000); // the display routine's fetch window (SET 7,H on 0x40xx)
        Assert.Equal(0, bus.Read(0xC000)); // the CPU reads a NOP inside the window
        Assert.Equal(1, bus.Ula.VideoBytesProcessed);

        bus.AfterOpcodeFetch(0xC000);
        Assert.Equal(0x26, bus.Read(0xC000)); // restored through the fetching mirror
        Assert.Equal(0x26, bus.Read(0x8000)); // the lower mirror of the same byte either
        Assert.Equal(0x26, bus.Read(0x4000)); // canonical D-FILE untouched
        Assert.Equal(0x26, bus.Read(0xFC00)); // the topmost mirror of the same byte either
    }

    [Fact]
    public void DisplayByteFetch_DecodesGlyphIntoScanline()
    {
        byte[] rom = Zx81TestMachine.MakeRom();
        rom[0x0F30] = 0x3C; // glyph row for char code 0x26, line 0, char page 0x0E00
        BuiltMachine built = Zx81Machine.Create(rom);
        Zx81Bus bus = Zx81TestMachine.Bus(built);
        Zx81TestMachine.Cpu(built).SetRegister("I", 0x0E);
        bus.Write(0x4000, 0x26); // bit 7 clear: inverse video

        bus.BeforeOpcodeFetch(0xC000);

        Assert.Equal(1, bus.Ula.VideoBytesProcessed);
        // The glyph row arrives inverted (bit 7 clear) and MSB first.
        Assert.Equal(unchecked((byte)~0x3C), bus.Ula.CaptureState().Scanline[0]);

        bus.AfterOpcodeFetch(0xC000);
        bus.Ula.FlushScanline(rowCounter: 24); // first content row, first scanline
        var frame = new uint[Zx81Display.Width * Zx81Display.Height];
        _ = bus.Display.CopyFrameTo(frame);
        Assert.Equal(0xFFFFFFFFu, frame[0]); // bit 7 leftmost
        Assert.Equal(0xFFFFFFFFu, frame[1]);
        Assert.Equal(0xFF000000u, frame[2]);
        Assert.Equal(0xFFFFFFFFu, frame[7]);
    }

    [Fact]
    public void FullScreenRedraw_AfterTopBorder_UpdatesAllRowsAcrossFrames()
    {
        byte[] rom = Zx81TestMachine.MakeRom();
        // Distinct 8-row glyphs for char codes 0x26 and 0x27 at char page 0x0E00 (bit 7 clear -> inverted).
        byte[] glyphA = [0x18, 0x24, 0x42, 0x7E, 0x42, 0x42, 0x42, 0x00];
        byte[] glyphB = [0x7C, 0x42, 0x42, 0x7C, 0x42, 0x42, 0x7C, 0x00];
        for (int line = 0; line < 8; line++)
        {
            rom[0x0E00 + (0x26 << 3) + line] = glyphA[line];
            rom[0x0E00 + (0x27 << 3) + line] = glyphB[line];
        }

        BuiltMachine built = Zx81Machine.Create(rom);
        Zx81Bus bus = Zx81TestMachine.Bus(built);
        Zx81TestMachine.Cpu(built).SetRegister("I", 0x0E);

        var frame1 = new uint[Zx81Display.Width * Zx81Display.Height];
        var frame2 = new uint[Zx81Display.Width * Zx81Display.Height];

        // Frame 1: 1-line top border (B=25), then all 24 content rows (B=24 down to 1, 8 scanlines each).
        // Put glyphA on row 0 (B=24) and row 23 (B=1).
        bus.Write(0x4000, 0x26);
        bus.Write(0x4017, 0x26);
        bus.Ula.FlushScanline(rowCounter: 25);
        for (byte rowCounter = 24; rowCounter >= 1; rowCounter--)
        {
            ushort rowAddress = (ushort)(0xC000 + (24 - rowCounter));
            for (int scanline = 0; scanline < 8; scanline++)
            {
                if (rowCounter is 24 or 1)
                {
                    bus.BeforeOpcodeFetch(rowAddress);
                    bus.AfterOpcodeFetch(rowAddress);
                }

                bus.Ula.FlushScanline(rowCounter);
            }
        }

        long versionAfterFrame1 = bus.Display.CopyFrameTo(frame1);
        AssertCellMatchesGlyph(frame1, row: 0, col: 0, glyphA);
        AssertCellMatchesGlyph(frame1, row: 23, col: 0, glyphA);

        // Frame 2: change row 0 to glyphB, add glyphB on row 12 (B=12), clear row 23.
        bus.Write(0x4000, 0x27);
        bus.Write(0x400C, 0x27);
        bus.Ula.FlushScanline(rowCounter: 25);
        for (byte rowCounter = 24; rowCounter >= 1; rowCounter--)
        {
            ushort rowAddress = (ushort)(0xC000 + (24 - rowCounter));
            for (int scanline = 0; scanline < 8; scanline++)
            {
                if (rowCounter is 24 or 12)
                {
                    bus.BeforeOpcodeFetch(rowAddress);
                    bus.AfterOpcodeFetch(rowAddress);
                }

                bus.Ula.FlushScanline(rowCounter);
            }
        }

        long versionAfterFrame2 = bus.Display.CopyFrameTo(frame2);
        Assert.True(versionAfterFrame2 > versionAfterFrame1);
        AssertCellMatchesGlyph(frame2, row: 0, col: 0, glyphB);
        AssertCellMatchesGlyph(frame2, row: 12, col: 0, glyphB);
        AssertCellAllBlack(frame2, row: 23, col: 0);
    }

    private static void AssertCellMatchesGlyph(uint[] frame, int row, int col, byte[] glyph)
    {
        for (int y = 0; y < 8; y++)
        {
            byte expected = unchecked((byte)~glyph[y]);
            int pixelRow = (row * 8) + y;
            for (int x = 0; x < 8; x++)
            {
                uint expectedPixel = ((expected >> (7 - x)) & 1) != 0 ? 0xFFFFFFFFu : 0xFF000000u;
                Assert.Equal(expectedPixel, frame[(pixelRow * Zx81Display.Width) + (col * 8) + x]);
            }
        }
    }

    private static void AssertCellAllBlack(uint[] frame, int row, int col)
    {
        for (int y = 0; y < 8; y++)
        {
            int pixelRow = (row * 8) + y;
            for (int x = 0; x < 8; x++)
            {
                Assert.Equal(0xFF000000u, frame[(pixelRow * Zx81Display.Width) + (col * 8) + x]);
            }
        }
    }

    [Fact]
    public void NonDisplayByteFetch_IsLeftAlone()
    {
        BuiltMachine built = Zx81Machine.Create(Zx81TestMachine.MakeRom());
        Zx81Bus bus = Zx81TestMachine.Bus(built);
        bus.Write(0x4000, 0x76); // HALT / newline: bit 6 set

        bus.BeforeOpcodeFetch(0xC000);
        Assert.Equal(0x76, bus.Read(0xC000)); // no NOP substitution
        Assert.Equal(0, bus.Ula.VideoBytesProcessed);
        bus.AfterOpcodeFetch(0xC000);
        Assert.Equal(0x76, bus.Read(0x4000));

        // And a fetch below the mirror never touches anything.
        bus.BeforeOpcodeFetch(0x0100);
        bus.AfterOpcodeFetch(0x0100);
        Assert.Equal(0, bus.Ula.VideoBytesProcessed);
    }

    [Fact]
    public void NmiTier_FiresEvery207T_WhileEnabled()
    {
        BuiltMachine built = Zx81Machine.Create(Zx81TestMachine.NmiLoopRom());
        Zx81Bus bus = Zx81TestMachine.Bus(built);

        _ = built.Machine.Run(Zx81Machine.FrameCycles, CancellationToken.None);

        // The ISR's counter is one byte: 65,000 T / 207 T = 314 requests, read back mod 256; the
        // request issued in the final step may still be unserviced.
        int counter = bus.Read(Zx81Bus.RamStart);
        Assert.InRange(counter, (Zx81Machine.FrameCycles / Zx81CpuPump.CyclesPerLine - 1) & 0xFF, (Zx81Machine.FrameCycles / Zx81CpuPump.CyclesPerLine) & 0xFF);
        // The NMI tier alone does not flush scanlines — that is the INT tier's job.
        Assert.Equal(0, bus.Ula.FlushCount);
    }

    [Fact]
    public void NmiTier_DisabledByDefault_AndAccumulatorClearsWhenDisabled()
    {
        var rom = Zx81TestMachine.NmiLoopRom();
        rom[0x0000] = 0x76; // HALT: no OUT — the generator stays off
        rom[0x0001] = 0x18; // JR -2
        rom[0x0002] = 0xFD;
        BuiltMachine built = Zx81Machine.Create(rom);
        Zx81Bus bus = Zx81TestMachine.Bus(built);

        _ = built.Machine.Run(Zx81Machine.FrameCycles, CancellationToken.None);
        Assert.Equal(0, bus.Read(Zx81Bus.RamStart));
        Assert.False(bus.Ula.NmiEnabled);

        // Re-enabling after a long disabled stretch must not fire a burst of stale NMIs.
        bus.Ports.Out(0x00FE, 0);
        Assert.True(bus.Ula.NmiEnabled);
        int counterBefore = bus.Read(Zx81Bus.RamStart);
        _ = built.Machine.Run(65_000, CancellationToken.None);
        int lines = bus.Read(Zx81Bus.RamStart) - counterBefore;
        Assert.InRange(lines, 1, Zx81Machine.FrameCycles / Zx81CpuPump.CyclesPerLine + 2);
    }

    [Fact]
    public void IntTier_FiresOnTheRWrap_AndFlushesScanlines()
    {
        BuiltMachine built = Zx81Machine.Create(Zx81TestMachine.IntLoopRom());
        Zx81Bus bus = Zx81TestMachine.Bus(built);

        _ = built.Machine.Run(10_000, CancellationToken.None);

        int counter = bus.Read(Zx81Bus.RamStart);
        // 10,000 T: wraps every ~512 T while halted (128 halt steps × 4 T) plus ISR time.
        Assert.True(counter >= 10, $"INT wraps: {counter}");
        // One flush per accepted interrupt; a wrap landing in the EI shadow is skipped by design
        // (the gate keeps the bookkeeping in step with the ISR that really runs).
        Assert.InRange(bus.Ula.FlushCount, counter - 2, counter);
    }

    [Fact]
    public void IntTier_GatedByIff1()
    {
        var rom = Zx81TestMachine.IntLoopRom();
        rom[0x0000] = 0x76; // HALT without EI — IFF1 stays clear
        rom[0x0001] = 0x18; // JR -2
        rom[0x0002] = 0xFD;
        BuiltMachine built = Zx81Machine.Create(rom);
        Zx81Bus bus = Zx81TestMachine.Bus(built);

        _ = built.Machine.Run(10_000, CancellationToken.None);

        // Wraps happen constantly with interrupts disabled (like the source machine's trace) but
        // the ULA's INT line must not reach the CPU: no counter, no flushes.
        Assert.Equal(0, bus.Read(Zx81Bus.RamStart));
        Assert.Equal(0, bus.Ula.FlushCount);
    }

    [Fact]
    public void Keyboard_8x5Matrix_ThroughPartialDecodePorts()
    {
        BuiltMachine built = Zx81Machine.Create(Zx81TestMachine.MakeRom());
        Zx81Bus bus = Zx81TestMachine.Bus(built);

        bus.Keyboard.SetKey(0, 0, pressed: true);
        // Row 0 selected (bit 0 of the high byte clear): column 0 reads low.
        Assert.Equal(0x1E, bus.Ports.In(0xFEFE) & 0x1F);
        // Row 1 selected instead: no key pressed there.
        Assert.Equal(0x1F, bus.Ports.In(0xFDFE) & 0x1F);
        // Partial decode: only A0 and the high byte matter — the low bits are ignored.
        Assert.Equal(bus.Ports.In(0xFEFE), bus.Ports.In(0x0000));
        Assert.Equal(bus.Ports.In(0xFEFE), bus.Ports.In(0x8254));
        // The idle bits sit at 0x60 (bits 5-6 high, EAR bit 7 low without a tape deck).
        Assert.Equal(0x60, bus.Ports.In(0xFEFF) & 0xE0);
    }

    [Fact]
    public void Ports_NmiEnableDisable_FollowBits0And1()
    {
        BuiltMachine built = Zx81Machine.Create(Zx81TestMachine.MakeRom());
        Zx81Bus bus = Zx81TestMachine.Bus(built);

        bus.Ports.Out(0x00FE, 0); // A0 clear: enable
        Assert.True(bus.Ula.NmiEnabled);
        bus.Ports.Out(0x00FD, 0); // A1 clear (A0 set): disable
        Assert.False(bus.Ula.NmiEnabled);
        // Partial decode: only A0/A1 decide, whatever the rest of the address is.
        bus.Ports.Out(0x1102, 0); // A0 clear only: enable again
        Assert.True(bus.Ula.NmiEnabled);
        bus.Ports.Out(0x1101, 0); // A1 clear only: disable
        Assert.False(bus.Ula.NmiEnabled);
        // Both bits clear: the disable is applied second, as in the source machine.
        bus.Ports.Out(0x1100, 0);
        Assert.False(bus.Ula.NmiEnabled);
    }

    [Fact]
    public void Keyboard_ResetReleasesEverything()
    {
        BuiltMachine built = Zx81Machine.Create(Zx81TestMachine.MakeRom());
        Zx81Bus bus = Zx81TestMachine.Bus(built);

        bus.Keyboard.SetKey(3, 2, pressed: true);
        Assert.Equal(0x1B, bus.Keyboard.ReadColumns(0xF7));
        bus.Keyboard.Reset();
        Assert.Equal(0x1F, bus.Keyboard.ReadColumns(0xF7));
    }

    [Fact]
    public void Snapshot_RoundTripsCpuRamKeyboardUlaAndNmiAccumulator()
    {
        byte[] rom = Zx81TestMachine.NmiLoopRom();
        BuiltMachine built = Zx81Machine.Create(rom);
        Zx81Bus bus = Zx81TestMachine.Bus(built);
        bus.Keyboard.SetKey(2, 1, pressed: true);
        _ = built.Machine.Run(5_000, CancellationToken.None); // NMI on, accumulator non-zero

        Zx81MachineState captured = bus.CaptureState(built.Machine.TotalCpuCycles);
        Assert.True(captured.IsValid);
        long pcBeforeCapture = bus.Cpu!.GetRegister("PC");
        int counterBeforeCapture = bus.Read(Zx81Bus.RamStart);
        int accumulator = captured.NmiCycleAccumulator;
        Assert.InRange(accumulator, 0, Zx81CpuPump.CyclesPerLine - 1);
        Assert.True(captured.Ula.NmiEnabled);

        // Serialize through the same record the session persists.
        var options = new JsonSerializerOptions { IncludeFields = true };
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(captured, options);
        Zx81MachineState restored = JsonSerializer.Deserialize<Zx81MachineState>(bytes, options)!;
        Assert.True(restored.IsValid);

        RunResult advanced = built.Machine.Run(5_000, CancellationToken.None);
        Assert.True(advanced.CyclesExecuted > 0);
        bus.RestoreState(restored);

        CpuZ80 cpu = bus.Cpu!;
        Assert.Equal(captured.TotalCycles, cpu.TotalCycles); // the core's cycles are restored; the runner's counter keeps counting
        Assert.Equal(pcBeforeCapture, cpu.GetRegister("PC"));
        Assert.Equal(counterBeforeCapture, bus.Read(Zx81Bus.RamStart));
        Assert.Equal(captured.Ram, bus.ReadMemoryBytes());
        Assert.Equal(captured.KeyRows, bus.Keyboard.CaptureState());
        Assert.Equal(accumulator, bus.Pump!.NmiCycleAccumulator);
        Zx81UlaState ula = bus.Ula.CaptureState();
        Assert.Equal(captured.Ula.NmiEnabled, ula.NmiEnabled);
        Assert.Equal(captured.Ula.ScanlineColumn, ula.ScanlineColumn);
        Assert.Equal(captured.Ula.LastRowCounter, ula.LastRowCounter);
        Assert.Equal(captured.Ula.ScanlinesThisRow, ula.ScanlinesThisRow);
        Assert.Equal(captured.Ula.VideoBytes, ula.VideoBytes);
        Assert.Equal(captured.Ula.FlushCount, ula.FlushCount);
        Assert.Equal(captured.Ula.Scanline, ula.Scanline);
    }

    [Fact]
    public void Snapshot_RejectsForeignData()
    {
        BuiltMachine built = Zx81Machine.Create(Zx81TestMachine.MakeRom());
        Zx81Bus bus = Zx81TestMachine.Bus(built);

        Assert.Throws<InvalidDataException>(() => bus.RestoreState(new Zx81MachineState(
            Version: 99,
            TotalCycles: 0,
            Cpu: new CpuSnapshot("Zilog Z80", 1, [1, 2, 3]),
            Ram: new byte[Zx81Bus.RamSize],
            KeyRows: new byte[8],
            NmiCycleAccumulator: 0,
            Ula: new Zx81UlaState(false, 0, 0xFF, 0, 0, 0, new byte[Zx81Display.Width / 8]))));
    }
}

/// <summary>Reads the whole 1 KB RAM back through the bus, for snapshot assertions.</summary>
internal static class Zx81BusExtensions
{
    public static byte[] ReadMemoryBytes(this Zx81Bus bus)
    {
        var ram = new byte[Zx81Bus.RamSize];
        for (int i = 0; i < ram.Length; i++)
        {
            ram[i] = bus.Read((uint)(Zx81Bus.RamStart + i));
        }

        return ram;
    }
}
