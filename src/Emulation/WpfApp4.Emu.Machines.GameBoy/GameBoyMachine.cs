using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Lr35902;
using WpfApp4.Emu.Devices.GameBoy;

namespace WpfApp4.Emu.Machines.GameBoy;

public sealed record GameBoyMachineSnapshot(CpuSnapshot Cpu, GameBoyBusSnapshot Bus, long TotalTCycles);

/// <summary>Headless DMG machine and frame/audio source.</summary>
public sealed class GameBoyMachine : IMachineFrameDisplay<GameBoyFrame>, IStereoAudioStreamSource
{
    private long _totalTCycles;

    public GameBoyMachine(byte[]? cartridgeImage = null, int sampleRate = 44_100)
    {
        Bus = new GameBoyBus(cartridgeImage is null ? null : new GameBoyCartridge(cartridgeImage), sampleRate);
        Cpu = new Lr35902Cpu(Bus, Bus.AdvanceTCycles);
        Reset();
    }

    public const int Width = GameBoyPpu.ScreenWidth;
    public const int Height = GameBoyPpu.ScreenHeight;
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
        var result = Cpu.Step();
        _totalTCycles += result.Cycles;
        if (Cpu.Stopped && (Bus.Interrupts.Requested & (byte)GameBoyInterrupt.Joypad) != 0) Cpu.WakeFromStop();
        return result;
    }

    public long RunFrame()
    {
        var startingFrame = Bus.FrameNumber;
        while (Bus.FrameNumber == startingFrame) StepInstruction();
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
        Bus.Reset();
        Cpu.Reset();
        _totalTCycles = 0;
    }
}
