using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Chips.C64.Contracts;
using WpfApp4.Emu.Chips.C64.VicII;

namespace WpfApp4.Emu.ChipDemos.Tools;

/// <summary>
/// Adapter cyklowego VIC-II (<see cref="C64VicIIPalRasterScheduler"/> + <see cref="C64VicIIRegisters"/> +
/// <see cref="C64VicIILiveFrameCapture"/>) dla dem i testera rejestrów bez pełnej maszyny C64.
/// </summary>
public sealed class CycleVicIIHost : IMemoryMapped
{
    public static readonly uint[] DefaultPalette =
    [
        0xFF000000, 0xFFFFFFFF, 0xFF813338, 0xFF75CEC8,
        0xFF8E3C97, 0xFF56AC4D, 0xFF2E2C9B, 0xFFEDF171,
        0xFF8E5029, 0xFF553800, 0xFFC46C71, 0xFF4A4A4A,
        0xFF7B7B7B, 0xFFA9FF9F, 0xFF706DEB, 0xFFB2B2B2
    ];

    private readonly Func<ushort, byte> _readVideoMemory;
    private readonly Func<ushort, byte> _readColorRam;
    private readonly uint[] _frameBuffer;
    private C64VicIIPalRasterScheduler _scheduler;
    private C64VicIILiveFrameCapture _capture;
    private C64VicIIFrame? _published;
    private C64VicIIFrame? _copied;

    public CycleVicIIHost(Func<ushort, byte> readVideoMemory, Func<ushort, byte> readColorRam, bool ntsc = false)
    {
        ArgumentNullException.ThrowIfNull(readVideoMemory);
        ArgumentNullException.ThrowIfNull(readColorRam);
        _readVideoMemory = readVideoMemory;
        _readColorRam = readColorRam;
        Profile = ntsc ? C64VicIITimingProfile.Ntsc6567R8 : C64VicIITimingProfile.Pal6569;
        Geometry = ntsc ? C64VicIIBorderGeometry.Ntsc6567R8 : C64VicIIBorderGeometry.Pal6569;
        FrameWidth = C64VicIIFrameRenderer.VisibleWidth;
        FrameHeight = Geometry.OutputHeight(Profile);
        BorderLeft = (C64VicIIFrameRenderer.VisibleWidth - C64VicIIFrameRenderer.WindowWidth) / 2;
        BorderTop = C64VicIIBorderGeometry.TopComparisonLine(rsel: true) - Geometry.VisibleFirstLine(Profile);
        _frameBuffer = new uint[FrameWidth * FrameHeight];
        (_scheduler, _capture) = CreatePipeline();
        Array.Fill(_frameBuffer, DefaultPalette[0]);
    }

    public string Name => C64VicIIRegisters.DeviceName;
    public C64VicIITimingProfile Profile { get; }
    public C64VicIIBorderGeometry Geometry { get; }
    public C64VicIIRegisters Registers { get; } = new();
    public int FrameWidth { get; }
    public int FrameHeight { get; }
    public int BorderLeft { get; }
    public int BorderTop { get; }
    public int CyclesPerLine => Profile.CyclesPerLine;
    public int LinesPerFrame => Profile.LinesPerFrame;
    public int RasterLine => _scheduler.RasterLine;
    public int RasterCycle => _scheduler.RasterCycle;
    public bool Irq => Registers.IrqAsserted;
    public bool BaLow => !_scheduler.BaHigh;
    public byte SpriteSpriteCollision => Registers.SpriteSpriteCollision;
    public byte SpriteBackgroundCollision => Registers.SpriteDataCollision;
    public ReadOnlySpan<uint> FrameBuffer => _frameBuffer;
    public long FrameCount { get; private set; }

    public byte Read(uint offset) => Registers.Read((ushort)(offset & 0x3F));

    public void Write(uint offset, byte value) => Registers.Write((ushort)(offset & 0x3F), value);

    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        for (long i = 0; i < cycles; i++)
        {
            C64VicIIPhaseResult result = _scheduler.Tick();
            _capture.Observe(result);
            if (_capture.LatestFrame is { } latest && !ReferenceEquals(latest, _published))
            {
                _published = latest;
                FrameCount++;
            }
        }

        Registers.RasterLine = _scheduler.RasterLine;
        if (_capture.LatestFrame is { } frame && !ReferenceEquals(frame, _copied))
        {
            _copied = frame;
            C64VicIIScanlineComposer.Lookup(frame.VisiblePixels.Span, DefaultPalette, DefaultPalette[0], _frameBuffer);
        }
    }

    public void Reset()
    {
        Registers.Reset();
        Registers.RasterLine = 0;
        _published = null;
        _copied = null;
        FrameCount = 0;
        (_scheduler, _capture) = CreatePipeline();
        Array.Fill(_frameBuffer, DefaultPalette[0]);
    }

    private (C64VicIIPalRasterScheduler Scheduler, C64VicIILiveFrameCapture Capture) CreatePipeline()
    {
        var host = new C64CycleHost(new IdleCpu(), new CallbackMemory(_readVideoMemory, _readColorRam));
        var scheduler = new C64VicIIPalRasterScheduler(
            host,
            bank: 0,
            screenMatrixBase: 0x0400,
            characterBase: 0x1000,
            d011: 0,
            d016: 0x08,
            profile: Profile,
            registers: Registers,
            dynamicBases: true);
        var capture = new C64VicIILiveFrameCapture(scheduler, Registers, Geometry, warmupFrames: 0, pixelBufferRing: 4);
        return (scheduler, capture);
    }

    private sealed class IdleCpu : IC64HostCpu
    {
        public ushort ProgramCounter => 0;
        public Mos6502BusTransfer? LastBusTransfer => null;
        public Mos6502TickResult Tick(bool rdyHigh, bool aecHigh) => Mos6502TickResult.Advanced;
        public void SetIrq(bool asserted) { }
        public void SetNmiPinHigh(bool high) { }
    }

    private sealed class CallbackMemory(Func<ushort, byte> readVideoMemory, Func<ushort, byte> readColorRam) : IC64HostMemory
    {
        public byte ReadVic(byte bank, ushort offset) => readVideoMemory((ushort)((bank << 14) | offset));
        public byte ReadVicColorRam(ushort offset) => (byte)(readColorRam(offset) & 0x0F);
        public byte ReadRam(ushort address) => readVideoMemory((ushort)(address & 0x3FFF));
    }
}
