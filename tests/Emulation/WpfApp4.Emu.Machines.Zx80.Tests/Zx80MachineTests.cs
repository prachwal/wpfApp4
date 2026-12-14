using System.Text.Json;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Machines.Zx80;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Zx80.Tests;

/// <summary>Shared helpers: hand-built ROMs, machine construction and the local ROM probe
/// (skipping, not failing, when the user's machine has no zx80.rom on disk).</summary>
internal static class Zx80TestMachine
{
    public const string RomFileName = "zx80.rom";

    public static byte[] MakeRom(int size = Zx80Bus.RomSize)
    {
        var rom = new byte[size];
        for (int i = 0; i < size; i++)
        {
            rom[i] = (byte)i;
        }

        return rom;
    }

    /// <summary>EI → HALT → jump back, with an IM 1 handler at 0x38 that marks A with 0x55.
    /// Every pump interrupt costs one pass, so flushes and A track the pump.</summary>
    public static byte[] HaltLoopRom()
    {
        var rom = new byte[Zx80Bus.RomSize];
        rom[0x0000] = 0xFB; // EI
        rom[0x0001] = 0x76; // HALT — the newline byte too
        rom[0x0002] = 0x18; // JR -2: back to the EI at 0x0001
        rom[0x0003] = 0xFD;
        rom[0x0038] = 0x3E; // IM 1 handler: LD A,0x55
        rom[0x0039] = 0x55;
        rom[0x003A] = 0xFB; // EI: the acceptance cleared IFF1; the loop must re-arm it
        rom[0x003B] = 0xC9; // RET
        return rom;
    }

    public static Zx80Bus Bus(BuiltMachine built) => (Zx80Bus)built.Machine.Bus;

    public static CpuZ80 Cpu(BuiltMachine built) => Bus(built).Cpu!;
}

/// <summary>Skipped unless the user has put the ROM in the ignored <c>roms/zx80</c> folder.</summary>
public sealed class LocalZx80FactAttribute : FactAttribute
{
    public LocalZx80FactAttribute()
    {
        if (LocalZx80Rom.Find() is null)
        {
            Skip = "Local file required: roms/zx80/zx80.rom";
        }
    }
}

internal static class LocalZx80Rom
{
    public static string? Find()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, "roms", "zx80", Zx80TestMachine.RomFileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}

public sealed class Zx80MachineTests
{
    [Fact]
    public void Create_RejectsWrongRomSize()
    {
        Assert.Throws<ArgumentException>(() => Zx80Machine.Create(new byte[1024]));
        Assert.Throws<ArgumentNullException>(() => Zx80Machine.Create(null!));
    }

    [Fact]
    public void Reset_LoadsRomAtZeroAndZeroesRam()
    {
        byte[] rom = Zx80TestMachine.MakeRom();
        BuiltMachine built = Zx80Machine.Create(rom);
        Zx80Bus bus = Zx80TestMachine.Bus(built);

        Assert.Equal(rom[0], bus.Read(0x0000));
        Assert.Equal(rom[0x0FFF], bus.Read(0x0FFF));
        Assert.Equal(0, bus.Read(Zx80Bus.RamStart));
        Assert.Equal(0, bus.Read(Zx80Bus.RamStart + Zx80Bus.RamSize - 1));
        // Unpopulated below RAM: reads float high, as on real hardware.
        Assert.Equal(0xFF, bus.Read(0x2000));
        Assert.Equal(0u, built.Machine.Cpu.ProgramCounter);
    }

    [Fact]
    public void Ram_IsMirrored_AcrossTheUpperAddressSpace()
    {
        BuiltMachine built = Zx80Machine.Create(Zx80TestMachine.MakeRom());
        Zx80Bus bus = Zx80TestMachine.Bus(built);

        bus.Write(0x4000, 0x5A);
        bus.Write(0x42AA, 0xA5);

        // 0x8000+ mirror reads the same 1 KB.
        Assert.Equal(0x5A, bus.Read(0x8000));
        Assert.Equal(0xA5, bus.Read(0x82AA));
        Assert.Equal(0x5A, bus.Read(0xC000));
        // And a mirror write lands in the same RAM.
        bus.Write(0xFFFF, 0x77);
        Assert.Equal(0x77, bus.Read(0x4000 | 0x3FF));
    }

    [Fact]
    public void DisplayByteFetch_NopsTheFetch_AndRestoresTheRamByte()
    {
        BuiltMachine built = Zx80Machine.Create(Zx80TestMachine.MakeRom());
        Zx80Bus bus = Zx80TestMachine.Bus(built);
        bus.Write(0x4000, 0x26); // bit 6 clear: display data

        bus.BeforeOpcodeFetch(0xC000); // the display routine's fetch window (SET 7,H on 0x40xx)
        Assert.Equal(0, bus.Read(0xC000)); // the CPU reads a NOP inside the window

        bus.AfterOpcodeFetch(0xC000);
        Assert.Equal(0x26, bus.Read(0xC000)); // restored through the mirror
        Assert.Equal(0x26, bus.Read(0x4000)); // canonical D-FILE untouched
    }

    [Fact]
    public void DisplayByteFetch_DecodesGlyphIntoScanline()
    {
        byte[] rom = Zx80TestMachine.MakeRom();
        rom[0x0F30] = 0x3C; // glyph row for char code 0x26, line 0, char page 0x0E00
        BuiltMachine built = Zx80Machine.Create(rom);
        Zx80Bus bus = Zx80TestMachine.Bus(built);
        Zx80TestMachine.Cpu(built).SetRegister("I", 0x0E);
        bus.Write(0x4000, 0x26); // bit 7 clear: inverse video

        bus.BeforeOpcodeFetch(0xC000);

        Assert.Equal(1, bus.Ula.VideoBytesProcessed);
        // The glyph row arrives inverted (bit 7 clear) and MSB first.
        Assert.Equal(unchecked((byte)~0x3C), bus.Ula.CaptureState().Scanline[0]);

        bus.AfterOpcodeFetch(0xC000);
        bus.Ula.FlushScanline(rowCounter: 24); // first content row, first scanline
        var frame = new uint[Zx80Display.Width * Zx80Display.Height];
        _ = bus.Display.CopyFrameTo(frame);
        Assert.Equal(0xFFFFFFFFu, frame[0]); // bit 7 leftmost
        Assert.Equal(0xFFFFFFFFu, frame[1]);
        Assert.Equal(0xFF000000u, frame[2]);
        Assert.Equal(0xFFFFFFFFu, frame[7]);
    }

    [Fact]
    public void NonDisplayByteFetch_IsLeftAlone()
    {
        BuiltMachine built = Zx80Machine.Create(Zx80TestMachine.MakeRom());
        Zx80Bus bus = Zx80TestMachine.Bus(built);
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
    public void HaltLoop_PumpRunsTheIm1Handler_AndFlushesScanlines()
    {
        BuiltMachine built = Zx80Machine.Create(Zx80TestMachine.HaltLoopRom());
        Zx80Bus bus = Zx80TestMachine.Bus(built);

        RunResult result = built.Machine.Run(20_000, CancellationToken.None);

        Assert.True(result.CyclesExecuted >= 20_000);
        Assert.Equal(0x55, Zx80TestMachine.Cpu(built).GetRegister("A")); // the ISR ran
        // One flush per pumped interrupt: the loop passes cost ~30 cycles each.
        Assert.True(bus.Ula.FlushCount > 100, $"flushes: {bus.Ula.FlushCount}");
    }

    [Fact]
    public void FlushScanline_WritesRowsByTheRomRowCounter_AndIgnoresTheBorder()
    {
        BuiltMachine built = Zx80Machine.Create(Zx80TestMachine.MakeRom());
        Zx80Bus bus = Zx80TestMachine.Bus(built);

        bus.Ula.FlushScanline(0x19); // border row: nothing drawn
        Assert.Equal(1, bus.Ula.FlushCount);
        bus.Ula.FlushScanline(24); // content row 0
        bus.Ula.FlushScanline(24);
        bus.Ula.FlushScanline(23); // content row 1

        var frame = new uint[Zx80Display.Width * Zx80Display.Height];
        _ = bus.Display.CopyFrameTo(frame);
        Assert.Equal(0xFF000000u, frame[0]); // border pass drew nothing; content rows were blank
        Assert.True(bus.Ula.LastRowCounter == 23);
        // The row change to 23 reset the scanline-within-row counter on that flush.
        Assert.Equal(1, bus.Ula.ScanlinesThisRow);
    }

    [Fact]
    public void Keyboard_8x5Matrix_ThroughPartialDecodePorts()
    {
        BuiltMachine built = Zx80Machine.Create(Zx80TestMachine.MakeRom());
        Zx80Bus bus = Zx80TestMachine.Bus(built);

        bus.Keyboard.SetKey(0, 0, pressed: true);
        // Row 0 selected (bit 0 of the high byte clear): column 0 reads low.
        Assert.Equal(0x1E, bus.Ports.In(0xFEFE) & 0x1F);
        // Row 1 selected instead: no key pressed there.
        Assert.Equal(0x1F, bus.Ports.In(0xFDFE) & 0x1F);
        // Partial decode: only A0 and the high byte matter — the low bits are ignored.
        Assert.Equal(bus.Ports.In(0xFEFE), bus.Ports.In(0x0000));
        Assert.Equal(bus.Ports.In(0xFEFE), bus.Ports.In(0x8254));
    }

    [Fact]
    public void Ports_SyncWindow_FollowsA0AndWrites()
    {
        BuiltMachine built = Zx80Machine.Create(Zx80TestMachine.MakeRom());
        Zx80Bus bus = Zx80TestMachine.Bus(built);

        bus.Ports.In(0xFFFE); // A0 clear
        Assert.True(bus.Ports.SyncActive);
        bus.Ports.In(0xFFFF); // A0 set
        Assert.True(bus.Ports.SyncActive); // still armed
        bus.Ports.Out(0x00FF, 0);
        Assert.False(bus.Ports.SyncActive);
    }

    [Fact]
    public void Keyboard_ResetReleasesEverything()
    {
        BuiltMachine built = Zx80Machine.Create(Zx80TestMachine.MakeRom());
        Zx80Bus bus = Zx80TestMachine.Bus(built);

        bus.Keyboard.SetKey(3, 2, pressed: true);
        Assert.Equal(0x1B, bus.Keyboard.ReadColumns(0xF7));
        bus.Keyboard.Reset();
        Assert.Equal(0x1F, bus.Keyboard.ReadColumns(0xF7));
    }

    [Fact]
    public void Snapshot_RoundTripsCpuRamKeyboardAndUla()
    {
        byte[] rom = Zx80TestMachine.HaltLoopRom();
        BuiltMachine built = Zx80Machine.Create(rom);
        Zx80Bus bus = Zx80TestMachine.Bus(built);
        _ = built.Machine.Run(5_000, CancellationToken.None);

        Zx80MachineState captured = bus.CaptureState(built.Machine.TotalCpuCycles);
        Assert.True(captured.IsValid);
        long pcBeforeCapture = bus.Cpu!.GetRegister("PC");
        long aBeforeCapture = bus.Cpu!.GetRegister("A");

        // Serialize through the same record the session persists.
        var options = new JsonSerializerOptions { IncludeFields = true };
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(captured, options);
        Zx80MachineState restored = JsonSerializer.Deserialize<Zx80MachineState>(bytes, options)!;
        Assert.True(restored.IsValid);

        RunResult advanced = built.Machine.Run(5_000, CancellationToken.None);
        Assert.True(advanced.CyclesExecuted > 0);
        bus.RestoreState(restored);

        CpuZ80 cpu = bus.Cpu!;
        Assert.Equal(captured.TotalCycles, cpu.TotalCycles); // the core's cycles are restored; the runner's counter keeps counting
        Assert.Equal(pcBeforeCapture, cpu.GetRegister("PC"));
        Assert.Equal(aBeforeCapture, cpu.GetRegister("A"));
        Assert.Equal(captured.Ram, bus.ReadMemoryBytes());
        Assert.Equal(captured.KeyRows, bus.Keyboard.CaptureState());
        Zx80UlaState ula = bus.Ula.CaptureState();
        Assert.Equal(captured.Ula.ScanlineColumn, ula.ScanlineColumn);
        Assert.Equal(captured.Ula.LastRowCounter, ula.LastRowCounter);
        Assert.Equal(captured.Ula.ScanlinesThisRow, ula.ScanlinesThisRow);
        Assert.Equal(captured.Ula.VideoBytes, ula.VideoBytes);
        Assert.Equal(captured.Ula.FlushCount, ula.FlushCount);
        Assert.Equal(captured.Ula.Scanline, ula.Scanline);
        Assert.Equal(0x55, Zx80TestMachine.Cpu(built).GetRegister("A")); // mid-run state resumed
    }

    [Fact]
    public void Snapshot_RejectsForeignData()
    {
        BuiltMachine built = Zx80Machine.Create(Zx80TestMachine.MakeRom());
        Zx80Bus bus = Zx80TestMachine.Bus(built);

        Assert.Throws<InvalidDataException>(() => bus.RestoreState(new Zx80MachineState(
            Version: 99,
            TotalCycles: 0,
            Cpu: new CpuSnapshot("Zilog Z80", 1, [1, 2, 3]),
            Ram: new byte[Zx80Bus.RamSize],
            KeyRows: new byte[8],
            Ula: new Zx80UlaState(0, 0xFF, 0, 0, 0, new byte[Zx80Display.Width / 8]))));
    }
}

/// <summary>Reads the whole 1 KB RAM back through the bus, for snapshot assertions.</summary>
internal static class Zx80BusExtensions
{
    public static byte[] ReadMemoryBytes(this Zx80Bus bus)
    {
        var ram = new byte[Zx80Bus.RamSize];
        for (int i = 0; i < ram.Length; i++)
        {
            ram[i] = bus.Read((uint)(Zx80Bus.RamStart + i));
        }

        return ram;
    }
}
