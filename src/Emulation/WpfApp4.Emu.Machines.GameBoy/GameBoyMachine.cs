using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Lr35902;
using WpfApp4.Emu.Devices.GameBoy;

namespace WpfApp4.Emu.Machines.GameBoy;

public sealed record GameBoyMachineSnapshot(CpuSnapshot Cpu, GameBoyBusSnapshot Bus, long TotalTCycles);

/// <summary>Headless DMG/CGB machine and frame/audio source.</summary>
public sealed class GameBoyMachine : IMachineFrameDisplay<GameBoyFrame>, IStereoAudioStreamSource
{
    private long _totalTCycles;
    private readonly int _dmgBootPalette;
    private readonly byte[]? _cartridgeImage;

    public GameBoyMachine(byte[]? cartridgeImage = null, int sampleRate = 44_100, bool isCgb = false, bool cgbRevisionC = false, GameBoyButtons bootButtons = GameBoyButtons.None)
    {
        _cartridgeImage = cartridgeImage;
        bool dmgCompatibility = isCgb && cartridgeImage is { Length: > 0x143 } && (cartridgeImage[0x143] & 0x80) == 0;
        if (dmgCompatibility) _dmgBootPalette = GameBoyDmgBootPalette.Select(cartridgeImage, bootButtons);
        Bus = new GameBoyBus(cartridgeImage is null ? null : new GameBoyCartridge(cartridgeImage), sampleRate, isCgb, dmgCompatibility, cgbRevisionC);
        Cpu = new Lr35902Cpu(Bus, Bus.AdvanceCpuTCycles, isDmg: !isCgb,
            cgbRevisionC: cgbRevisionC, doubleSpeed: isCgb ? () => Bus.DoubleSpeed : null);
        Bus.CpuHalted = () => Cpu.Halted && !Cpu.Stopped;
        Reset();
    }

    public bool IsCgb => Bus.IsCgb;

    public const int Width = GameBoyPpu.ScreenWidth;
    public const int Height = GameBoyPpu.ScreenHeight;
    public const int FrameTCycles = 456 * 154;
    public int Columns => 0;
    public int Rows => 0;
    public ReadOnlySpan<byte> TextCells => ReadOnlySpan<byte>.Empty;
    public (int Width, int Height) FrameSize => (Width, Height);
    public long FrameVersion => Bus.FrameNumber;
    public int SampleRate => Bus.Apu.SampleRate;
    public long TotalTCycles => _totalTCycles;
    public GameBoyBus Bus { get; }
    public Lr35902Cpu Cpu { get; }

    // perf-reviewed 2026-12-12: instruction dispatch advances timer/APU/PPU without hot-path allocations. Release 1M JP,
    // LCD on, APU off, best of 5 runs: 158.0 -> 157.7 ms after adding the OAM DMA bus check.
    public CpuStepResult StepInstruction()
    {
        var beforeBusCycles = Bus.TotalTCycles;
        var result = Cpu.Step();
        var elapsed = (int)(Bus.TotalTCycles - beforeBusCycles);
        _totalTCycles += elapsed;
        if (Cpu.Stopped)
        {
            if (Bus.TryPerformSpeedSwitch())
            {
                Cpu.WakeFromStop();
                return new CpuStepResult(elapsed, false);
            }
            if ((Bus.Interrupts.Requested & (byte)GameBoyInterrupt.Joypad) != 0)
                Cpu.WakeFromStop();
        }
        return elapsed == result.Cycles ? result : new CpuStepResult(elapsed, result.Halted);
    }

    // perf-reviewed 2026-12-19: Release 100 frames, best of 3, 103.5 -> 106.6 ms with LCD on.
    public long RunFrame()
    {
        var startingFrame = Bus.FrameNumber;
        // LCD may remain off indefinitely. Keep the host responsive in that case.
        long deadline = _totalTCycles + FrameTCycles * (Bus.DoubleSpeed ? 2 : 1);
        while (Bus.FrameNumber == startingFrame && _totalTCycles < deadline) StepInstruction();
        return _totalTCycles;
    }

    public void SetButtons(GameBoyButtons buttons)
    {
        var falling = Bus.Joypad.Buttons & ~buttons;
        Bus.Joypad.SetButtons(buttons);
        if (falling != 0) Cpu.WakeFromStop();
    }

    public long CopyFrameTo(Span<uint> argb)
    {
        if (argb.Length != Width * Height) throw new ArgumentException($"Game Boy frame must be {Width}x{Height}.", nameof(argb));
        var source = Bus.Ppu.Framebuffer.Span;
        for (var i = 0; i < source.Length; i++) argb[i] = unchecked((uint)source[i]);
        return Bus.FrameNumber;
    }

    public int ReadStereoSamples(Span<short> interleaved) => Bus.Apu.ReadStereoSamples(interleaved);
    public int ReadSamples(Span<short> destination) => Bus.Apu.ReadSamples(destination);

    public GameBoyMachineSnapshot Capture() => new(Cpu.Capture(), Bus.CaptureState(), _totalTCycles);

    public void Restore(GameBoyMachineSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.TotalTCycles < 0 || snapshot.TotalTCycles != snapshot.Bus.TotalTCycles)
            throw new ArgumentException("Invalid Game Boy machine snapshot.", nameof(snapshot));
        Bus.RestoreState(snapshot.Bus);
        Cpu.Restore(snapshot.Cpu);
        _totalTCycles = snapshot.TotalTCycles;
    }

    public void Reset()
    {
        var heldButtons = Bus.Joypad.Buttons;
        Bus.Reset();
        if (Bus.Ppu.DmgCompatibility)
        {
            int palette = heldButtons != GameBoyButtons.None
                ? GameBoyDmgBootPalette.Select(_cartridgeImage, heldButtons)
                : _dmgBootPalette;
            GameBoyDmgBootPalette.Apply(Bus.Ppu, palette);
        }
        Cpu.Reset();
        if (IsCgb)
        {
            Cpu.SetRegister("AF", 0x1180);
            Cpu.SetRegister("BC", 0x0000);
            Cpu.SetRegister("DE", 0xFF56);
            Cpu.SetRegister("HL", 0x000D);
        }
        _totalTCycles = 0;
    }
}
