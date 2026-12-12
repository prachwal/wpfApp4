using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Devices.Nes;

namespace WpfApp4.Emu.Machines.Nes;

/// <summary>
/// The NES: Ricoh 2A03 CPU core on <see cref="NesBus"/>. OAM and DMC DMA run inside the bus (<see cref="NesDma"/>), so <c>Cpu.Step()</c> is
/// the whole machine loop; the APU feeds <see cref="Audio"/> (44.1 kHz mono) and the PPU draws the 256x240 picture shown by <see cref="CopyFrameTo"/>.
/// </summary>
public sealed class NesMachine : IMachineFrameDisplay
{
    /// <summary>Width to height of one pixel on a television (nesdev "Overscan"/"PPU palettes": 8:7 for the 2C02 pixel clock).</summary>
    public const double PixelAspectRatio = 8.0 / 7.0;

    private const ushort SnapshotFormatVersion = 1;
    private const int Width = 256;
    private const int Height = 240;

    private readonly NesMachineSnapshot _powerOn;

    private NesMachine(NesProfile profile, NesBus bus, Cpu6502 cpu, NesAudioResampler audio)
    {
        Profile = profile;
        Bus = bus;
        Cpu = cpu;
        Audio = audio;
        _powerOn = Capture(); // the state of a freshly powered console: PowerCycle returns to it
    }

    public NesProfile Profile { get; }

    public NesBus Bus { get; }

    public Cpu6502 Cpu { get; }

    /// <summary>The sound the APU produced, resampled to 44.1 kHz (the host's audio thread reads it).</summary>
    public NesAudioResampler Audio { get; }

    public (int Width, int Height) FrameSize => (Width, Height);

    /// <summary>The number of frames the PPU has finished since power on.</summary>
    public long FrameVersion => Bus.Ppu.FrameCount;

    // The NES draws no text screen.
    public ReadOnlySpan<byte> TextCells => ReadOnlySpan<byte>.Empty;

    public int Columns => 0;

    public int Rows => 0;

    /// <summary>Builds a machine from an iNES / NES 2.0 file; null leaves the cartridge slot empty (the bus reads open bus there).</summary>
    public static NesMachine Create(NesProfile profile, byte[]? cartridgeFile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        INesMapper mapper = cartridgeFile is null ? new NullMapper() : NesMapperFactory.Create(NesCartridge.Parse(cartridgeFile));
        var bus = new NesBus(profile, mapper);
        var audio = new NesAudioResampler(profile.Timing.CpuClockHz);
        bus.Apu.Sink = audio;
        var cpu = new Cpu6502(bus, Cpu6502Variant.Ricoh2A03);
        bus.Cpu = cpu;
        // A real reset takes 7 CPU cycles; the vector fetch above ran two of them, so the PPU is at dot 21 (NTSC)
        // when the first instruction starts, as in the PPU column of nestest.log.
        bus.AdvanceTo(7L * profile.Timing.CpuDivisor);
        return new NesMachine(profile, bus, cpu, audio);
    }

    /// <summary>
    /// Runs the machine to the end of the current PPU frame (the frame count goes up by one; the last instruction may run a few
    /// cycles into the next frame). The length is not a fixed cycle count: a frame is 29780.5 CPU cycles on NTSC and 33247.5 on PAL.
    /// A jammed CPU does not stop time: the bus clock keeps running, so the picture and the sound go on.
    /// </summary>
    // perf-reviewed 2026-12-11: the loop adds one FrameCount compare and one Cycles test per instruction to Cpu.Step; no allocation
    // (the guard calls AdvanceTo, which does not allocate either). The audio sink is attached by Create: the same StepFrame run
    // (NesPerformanceBenchmarkTests, Release, best of 5 x 120 frames, rendering + 64 sprites + 5 channels + DMA, machine loaded by
    // other builds) measured 3.46 / 3.56 ms/frame without the sink and 3.74 / 3.88 / 3.99 with it: about +0.3 ms/frame (one
    // interface call and the box filter per CPU cycle), 0 B allocated either way.
    public void StepFrame()
    {
        var ppu = Bus.Ppu;
        var cpu = Cpu;
        long target = ppu.FrameCount + 1;
        while (ppu.FrameCount < target)
        {
            if (cpu.Step().Cycles == 0)
            {
                Bus.AdvanceTo(Bus.MasterClock + Profile.Timing.CpuDivisor); // jammed: only the devices run
            }
        }
    }

    /// <summary>Sets the buttons of a controller port (1 or 2): bit 0 = A, 1 = B, 2 = Select, 3 = Start, 4 = Up, 5 = Down, 6 = Left, 7 = Right.</summary>
    public void SetButtons(int port, byte buttons)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(port, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, 2);
        Bus.Pads[port - 1].Buttons = buttons;
    }

    /// <summary>Copies the picture of the last finished frame (ARGB, 256x240) and returns <see cref="FrameVersion"/>.</summary>
    public long CopyFrameTo(Span<uint> argb)
    {
        if (argb.Length != Width * Height)
        {
            throw new ArgumentException("The frame buffer must hold 256x240 pixels.", nameof(argb));
        }

        Bus.Ppu.Frame.CopyTo(argb);
        return Bus.Ppu.FrameCount;
    }

    /// <summary>
    /// Reset button: the PPU and APU take their reset state (the APU rewrites its last $4017 value as at power up), RAM stays,
    /// and the CPU runs the 7-cycle reset sequence (SP drops by 3); devices run along on the bus clock.
    /// </summary>
    public void Reset()
    {
        Bus.Ppu.Reset();
        Bus.Apu.Reset();
        Bus.Dma.Reset();
        long start = Bus.MasterClock;
        Cpu.Reset(); // the two vector reads are the last two of the 7 cycles
        Bus.AdvanceTo(start + (7L * Profile.Timing.CpuDivisor));
    }

    /// <summary>
    /// Switching the console off and on: every device returns to its power-on state (RAM clear, PPU, APU, mapper registers and the audio
    /// buffer as new). Battery-backed cartridge RAM keeps its contents and the buttons held on the pads stay held.
    /// </summary>
    // ponytail: the power-on state is one snapshot taken at construction (about 0.3 MB per machine); a per-device PowerOn would be smaller.
    public void PowerCycle()
    {
        byte[]? battery = Bus.Mapper.BatteryRam?.ToArray();
        byte pad1 = Bus.Pads[0].Buttons;
        byte pad2 = Bus.Pads[1].Buttons;

        Restore(_powerOn);

        battery?.CopyTo(Bus.Mapper.BatteryRam!, 0);
        Bus.Pads[0].Buttons = pad1;
        Bus.Pads[1].Buttons = pad2;
    }

    /// <summary>Saves the whole machine. Call it between instructions (not from inside a bus access).</summary>
    public NesMachineSnapshot Capture()
    {
        var io = NesStateIo.CreateWriter();
        Bus.SyncState(io);
        Audio.SyncState(io);
        return new NesMachineSnapshot(SnapshotFormatVersion, Profile.Id, Bus.Mapper.GetType().Name, Cpu.Capture(), io.ToArray(), Bus.Mapper.CaptureState());
    }

    /// <summary>
    /// Loads a snapshot taken from a machine of the same profile and cartridge type; the run continues bit for bit from the saved
    /// moment. A snapshot of another profile or mapper is refused before anything changes; damaged section data may leave the machine
    /// half restored (power cycle it).
    /// </summary>
    public void Restore(NesMachineSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.FormatVersion != SnapshotFormatVersion)
        {
            throw new ArgumentException("Unsupported NES snapshot version.", nameof(snapshot));
        }

        if (snapshot.ProfileId != Profile.Id || snapshot.MapperType != Bus.Mapper.GetType().Name)
        {
            throw new ArgumentException("The snapshot was taken from another NES profile or cartridge type.", nameof(snapshot));
        }

        Bus.Mapper.RestoreState(snapshot.Mapper);
        var io = NesStateIo.CreateReader(snapshot.Devices);
        Bus.SyncState(io);
        Audio.SyncState(io);
        io.EnsureEnd();
        Cpu.Restore(snapshot.Cpu);
    }
}
