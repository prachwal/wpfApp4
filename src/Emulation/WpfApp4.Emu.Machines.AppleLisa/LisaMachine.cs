using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Devices.Via6522;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Machines.AppleLisa;

public sealed record AppleLisaBusSnapshot(byte[] Ram, byte[] FloppyRam, LisaMmuSnapshot Mmu, Via6522State Cops, Via6522State Parallel,
    byte VideoLatch, bool VblankMask, bool VblankPending, Scc8530Snapshot? Scc = null, int VblankStatusCycles = 0, ulong[]? RomWindowTaken = null,
    LisaCopsSnapshot? KeyboardCops = null, LisaFloppyControllerState? Floppy = null, LisaProFileDriveState? ProFile = null);
public sealed record AppleLisaMachineSnapshot(CpuSnapshot Cpu, AppleLisaBusSnapshot Bus, LisaVideoSnapshot Video,
    long CopsClockRemainder, long ParallelClockRemainder, LisaAudioSnapshot? Audio = null);

public sealed class AppleLisaMachine : IMachineFrameDisplay
{
    private readonly uint[] _presentFrame = new uint[AppleLisaProfile.Width * AppleLisaProfile.Height];
    private readonly LisaMachineClock _clock;
    private long _frameVersion;

    private AppleLisaMachine(Machine machine, AppleLisaBus bus, LisaVideo video, LisaAudio audio, LisaMachineClock clock)
    { Machine = machine; Bus = bus; Video = video; Audio = audio; _clock = clock; }
    public Machine Machine { get; }
    public AppleLisaBus Bus { get; }
    public LisaVideo Video { get; }
    public LisaAudio Audio { get; }
    public long FrameVersion => _frameVersion;
    public ReadOnlySpan<byte> TextCells => ReadOnlySpan<byte>.Empty;
    public int Columns => 0;
    public int Rows => 0;
    public (int Width, int Height) FrameSize => (AppleLisaProfile.Width, AppleLisaProfile.Height);

    public static AppleLisaMachine Create(AppleLisaProfile profile, byte[] rom)
    {
        ArgumentNullException.ThrowIfNull(profile); ArgumentNullException.ThrowIfNull(rom);
        if (rom.Length != 0x4000) throw new ArgumentException("Lisa boot ROM must be 16 KiB.", nameof(rom));
        Via6522 cops = new(), parallel = new(); Scc8530 scc = new();
        AppleLisaBus bus = new(rom, profile.RamBytes, cops: cops, parallel: parallel, scc: scc, hasWidget: profile.HasWidget);
        Cpu68000 cpu = new(bus);
        LisaVideo video = new();
        LisaAudio audio = new(cops);
        LisaMachineClock clock = new(bus, video, cops, parallel, scc, cpu, audio);
        Machine machine = new(cpu, bus, [clock], new MachineTiming(AppleLisaProfile.CpuClockHz), continueWhenHalted: true);
        AppleLisaMachine result = new(machine, bus, video, audio, clock);
        video.Render(bus.Ram, bus.VideoLatch);
        return result;
    }

    public void AdvanceFrame(CancellationToken cancellationToken = default)
    {
        _ = Machine.Run(AppleLisaProfile.CpuClockHz / 60, cancellationToken);
        RefreshFrame();
    }
    public void RefreshFrame() => Video.Render(Bus.Ram, Bus.VideoLatch);
    /// <summary>Queues one raw COPS byte for the keyboard VIA; the next clock slices hand it over (ORA + CA1).</summary>
    public bool TryQueueKey(byte code) => Bus.Cops.TryQueueKey(code);
    /// <summary>
    /// Queues one keyboard event in the framing the boot ROM reads: the $80 prefix and the event code, which the ROM stores
    /// at $01B2 ($FE2D40-$FE2D7C).
    /// </summary>
    public bool TryQueueKeyEvent(byte code) => Bus.Cops.QueueKeyEvent(code);
    /// <summary>Queues the programmatic power-off event ($80 + $FB); the ROM's handler then writes the system-control block.</summary>
    public bool TryQueuePowerOff() => Bus.Cops.QueueKeyEvent(LisaCops.PowerOff);
    /// <summary>Queues a pointer packet [$00, dx, dy] (with the present marker on the first one); the ROM scales it itself.</summary>
    public bool TryQueueMouse(int deltaX, int deltaY) => Bus.Cops.QueueMouse(deltaX, deltaY);
    /// <summary>
    /// Queues the button: a press is the byte the ROM's hit loop turns into the id of the region under the pointer, a
    /// release arms that hit test again.
    /// </summary>
    public bool TryQueueButton(bool pressed) => Bus.Cops.QueueButton(pressed);
    /// <summary>
    /// The pointer the boot ROM keeps in low RAM: cursor X at $486, Y at $488 (it mirrors both to $496/$498 for its own hit
    /// test) and the combined-motion threshold at $48E. False until the ROM has set the pointer up.
    /// </summary>
    public bool TryReadPointerPosition(out int x, out int y, out int threshold)
    {
        x = (Bus.Ram[0x486] << 8) | Bus.Ram[0x487];
        y = (Bus.Ram[0x488] << 8) | Bus.Ram[0x489];
        threshold = (Bus.Ram[0x48E] << 8) | Bus.Ram[0x48F];
        return x is > 0 and <= LisaMouse.MaxX && y is > 0 and <= LisaMouse.MaxY;
    }
    /// <summary>Offers a byte to the SCC receiver; the next clock slice raises the interrupt. False while the receiver cannot take it.</summary>
    public bool TryReceiveSccByte(int channel, byte value)
    {
        if (!Bus.Scc.CanReceive(channel)) return false;
        Bus.Scc.Receive(channel, value);
        return true;
    }
    public long CopyFrameTo(Span<uint> argb) { Video.CopyTo(argb); _frameVersion++; return _frameVersion; }

    public AppleLisaMachineSnapshot Capture() => new(Machine.Cpu.Capture(), new((byte[])Bus.Ram.Clone(), (byte[])Bus.FloppyRam.Clone(),
        Bus.Mmu.Capture(), Bus.CopsVia.CaptureState(), Bus.ParallelVia.CaptureState(), Bus.VideoLatch, Bus.VblankMasked, Bus.VblankPending, Bus.Scc.Capture(), Bus.VblankStatusCycles, Bus.CaptureRomWindow(), Bus.Cops.Capture(), Bus.Floppy.Capture(), Bus.ProFile.Capture()),
        Video.Capture(), _clock.CopsRemainder, _clock.ParallelRemainder, Audio.Capture());

    public void Restore(AppleLisaMachineSnapshot state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Bus.Ram.Length != Bus.Ram.Length || state.Bus.FloppyRam.Length != Bus.FloppyRam.Length) throw new ArgumentException("Invalid Lisa snapshot.", nameof(state));
        state.Bus.Ram.CopyTo(Bus.Ram, 0); state.Bus.FloppyRam.CopyTo(Bus.FloppyRam, 0); Bus.Mmu.Restore(state.Bus.Mmu);
        Bus.CopsVia.RestoreState(state.Bus.Cops); Bus.ParallelVia.RestoreState(state.Bus.Parallel);
        Bus.Floppy.Restore(state.Bus.Floppy); Bus.SyncFloppyInterrupt();
        if (state.Bus.ProFile is null) Bus.ProFile.Reset(); else Bus.ProFile.Restore(state.Bus.ProFile);
        if (state.Bus.Scc is null) Bus.Scc.Reset();
        else Bus.Scc.Restore(state.Bus.Scc);
        Bus.RestoreControls(state.Bus.VideoLatch, state.Bus.VblankMask, state.Bus.VblankPending, state.Bus.VblankStatusCycles);
        Bus.RestoreRomWindow(state.Bus.RomWindowTaken);
        if (state.Bus.KeyboardCops is null) Bus.Cops.Reset(); else Bus.Cops.Restore(state.Bus.KeyboardCops);
        Video.Restore(state.Video);
        if (state.Audio is null) Audio.Reset(); else Audio.Restore(state.Audio);
        _clock.RestoreRemainders(state.CopsClockRemainder, state.ParallelClockRemainder);
        Machine.Cpu.Restore(state.Cpu); ((Cpu68000)Machine.Cpu).SetInterruptLevel(_clock.InterruptLevel);
    }
    public void Reset() { Bus.Reset(); Machine.Reset(); RefreshFrame(); }
}

internal sealed class LisaMachineClock(AppleLisaBus bus, LisaVideo video, Via6522 cops, Via6522 parallel, Scc8530 scc, Cpu68000 cpu, LisaAudio audio) : IDevice
{
    private long _copsRemainder, _parallelRemainder;
    public string Name => "Lisa device clock";
    public long CopsRemainder => _copsRemainder;
    public long ParallelRemainder => _parallelRemainder;
    public int InterruptLevel => Math.Max(scc.Irq ? 6 : 0, Math.Max(cops.Irq ? 2 : 0, Math.Max(parallel.Irq ? 1 : 0, bus.VblankPending && bus.VblankMasked ? 1 : 0)));
    public void RestoreRemainders(long copsRemainder, long parallelRemainder)
    {
        if (copsRemainder is < 0 or >= 10 || parallelRemainder is < 0 or >= 5) throw new ArgumentOutOfRangeException(nameof(copsRemainder));
        _copsRemainder = copsRemainder; _parallelRemainder = parallelRemainder;
    }
    public void Reset() { _copsRemainder = _parallelRemainder = 0; cops.Reset(); parallel.Reset(); scc.Reset(); audio.Reset(); }
    public void Advance(long cycles)
    {
        long copsTotal = cycles + _copsRemainder, parallelTotal = cycles + _parallelRemainder;
        long copsTicks = copsTotal / 10, parallelTicks = parallelTotal / 5;
        _copsRemainder = copsTotal % 10; _parallelRemainder = parallelTotal % 5;
        if (copsTicks > 0) cops.Advance(copsTicks);
        if (bus.Cops.HasWork) bus.Cops.Advance(cycles);
        if (parallelTicks > 0) parallel.Advance(parallelTicks);
        scc.Advance(cycles);
        audio.Advance(cycles);
        // perf-reviewed 2026-12-09: inactive VBL status adds only a false-branch guard; Release best-of-5 129.542 -> 128.496 ms / 30M CPU cycles (within noise).
        if (bus.VblankStatusCycles > 0) bus.AdvanceVblankStatus(cycles);
        if (video.Advance(cycles)) bus.RaiseVblank();
        cpu.SetInterruptLevel(InterruptLevel);
    }
}
