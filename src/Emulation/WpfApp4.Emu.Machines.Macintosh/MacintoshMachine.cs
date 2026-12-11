using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Devices.Via6522;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Abstractions.Chips;

namespace WpfApp4.Emu.Machines.Macintosh;

/// <summary>Macintosh Classic hardware MVP: CPU, ROM overlay, RAM, VIA 6522 and memory-mapped video/audio.</summary>
public sealed class MacintoshMachine : IMachineFrameDisplay
{
    private readonly uint[] _frame = new uint[MacVideoAudio.Width * MacVideoAudio.Height];
    private long _frameVersion;
    private long _frameCycles;
    private readonly MacViaClock _viaClock;
    private readonly MacDiskSpeed _diskSpeed = new();

    private MacintoshMachine(Machine machine, MacintoshBus bus, Via6522 via, Scc8530 scc, MacRtc rtc, MacKeyboard keyboard, MacMouse mouse, MacViaClock viaClock, MacVideoAudio videoAudio)
    { Machine = machine; Bus = bus; Via = via; Scc = scc; Rtc = rtc; Keyboard = keyboard; Mouse = mouse; _viaClock = viaClock; VideoAudio = videoAudio; }
    public Machine Machine { get; }
    public MacintoshBus Bus { get; }
    public Via6522 Via { get; }
    public Scc8530 Scc { get; }
    public MacRtc Rtc { get; }
    public MacKeyboard Keyboard { get; }
    public MacMouse Mouse { get; }
    public MacIwm Iwm => Bus.Iwm;
    /// <summary>The internal drive.</summary>
    public MacSonyDrive Drive => Bus.Iwm.Drive;
    /// <summary>The drive on the external connector: 400K single-sided on the 128K/512K, 800K double-sided on the Plus (the drive each model was sold with).</summary>
    public MacSonyDrive ExternalDrive => Bus.Iwm.External!;
    public MacSonyDrive DriveAt(int index) => index == 0 ? Drive : index == 1 ? ExternalDrive : throw new ArgumentOutOfRangeException(nameof(index));
    public MacVideoAudio VideoAudio { get; }
    public bool TryReceiveSccByte(int channel, byte value)
    {
        if (!Scc.CanReceive(channel)) return false;
        Scc.Receive(channel, value);
        Bus.UpdateInterrupt();
        return true;
    }
    public long FrameVersion => _frameVersion;
    public ReadOnlySpan<byte> TextCells => ReadOnlySpan<byte>.Empty;
    public int Columns => 0;
    public int Rows => 0;
    public (int Width, int Height) FrameSize => (MacVideoAudio.Width, MacVideoAudio.Height);

    /// <summary>SCC clock (PCLK and RTxC) of the Macintosh: 3.672 MHz (Apple Macintosh Technical Information, THE SCC).</summary>
    public const long SccClockHz = 3_672_000;

    /// <param name="clockSeconds">With a value the machine has a working battery: the clock runs from it (seconds since 1904) and the parameter RAM is valid. Without it both are empty, like a dead battery (the ROM then starts the clock at 1904).</param>
    public static MacintoshMachine Create(MacintoshProfile profile, byte[] rom, uint? clockSeconds = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(rom);
        if (rom.Length != profile.RomBytes) throw new ArgumentException("ROM length does not match Macintosh profile.", nameof(rom));
        Via6522 via = new();
        Scc8530 scc = new();
        scc.SetClocks(MacintoshProfile.CpuClockHz, SccClockHz);
        MacRtc rtc = new(profile.PramBytes);
        if (clockSeconds is { } seconds) rtc.FitBattery(seconds);
        MacKeyboard keyboard = new(via, profile.Id == "mac-plus" ? (byte)0x0B : (byte)0x09);
        int sides = profile.Id == "mac-plus" ? 2 : 1;
        MacIwm iwm = new(new MacSonyDrive(sides), new MacSonyDrive(sides));
        MacintoshBus bus = new(rom, profile.RamBytes, via, scc, rtc, keyboard, iwm);
        MacMouse mouse = new(via, scc, bus);
        mouse.Reset();
        Cpu68000 cpu = new(bus);
        MacViaClock viaClock = new(via, bus, rtc);
        bus.AttachCpu(cpu);
        Machine machine = new(cpu, bus, [viaClock, keyboard, iwm, scc], new MachineTiming(MacintoshProfile.CpuClockHz));
        MacintoshMachine result = new(machine, bus, via, scc, rtc, keyboard, mouse, viaClock, new MacVideoAudio());
        MacVideoAudio.Render(bus.Ram, false, result._frame);
        return result;
    }

    public void AdvanceFrame(CancellationToken cancellationToken = default)
    {
        const long cyclesPerFrame = MacintoshProfile.CpuClockHz / 60;
        long cycles = 0;
        while (cycles < cyclesPerFrame)
        {
            long budget = Mouse.HasPendingMotion ? Math.Min(8_000, cyclesPerFrame - cycles) : cyclesPerFrame - cycles;
            long step = Machine.Run(budget, cancellationToken).CyclesExecuted;
            if (step <= 0) break;
            cycles += step;
            if (Mouse.HasPendingMotion) Mouse.Advance(step);
        }
        _frameCycles += cycles;
        RefreshFrame();
    }

    /// <summary>PB7 is the sound enable (high = off). While it is an input after reset the pin is pulled up, so the sound is off until the ROM makes it an output and clears it (Apple Macintosh Technical Information, VIA port B).</summary>
    public bool SoundMuted => (Via.PortBDirection & 0x80) == 0 || (Via.PortBOutput & 0x80) != 0;

    public void RefreshFrame()
    {
        MacVideoAudio.Render(Bus.Ram, (Bus.EffectivePortA & 0x40) == 0, _frame); // PA6 high = main screen buffer (MAME mac128.cpp)
        UpdateDiskSpeed();
        VideoAudio.ExtractAudio(Bus.Ram, (Bus.EffectivePortA & 0x08) == 0, SoundMuted, Bus.EffectivePortA & 0x07);
    }

    /// <summary>Both drives' speed comes from the low bytes of the sound buffer, one pulse word per scanline.</summary>
    private void UpdateDiskSpeed()
    {
        byte[] ram = Bus.Ram;
        int start = ram.Length - ((Bus.EffectivePortA & 0x08) == 0 ? 0x5F00 : 0x0300);
        for (int i = 0; i < MacVideoAudio.SamplesPerFrame; i++)
            if (_diskSpeed.Push(ram[start + 2 * i + 1], out double rpm)) { Drive.SetPwmRpm(rpm); ExternalDrive.SetPwmRpm(rpm); }
    }

    public long CopyFrameTo(Span<uint> argb)
    {
        if (argb.Length != _frame.Length) throw new ArgumentException("Buffer must be 512x342 pixels.", nameof(argb));
        _frame.CopyTo(argb);
        return ++_frameVersion;
    }

    public MacintoshMachineSnapshot Capture()
    {
        Iwm.FlushWrites(); // bits written to the track under the head are not part of the snapshot, so they go into the image first
        (int read, int count) = VideoAudio.AudioPosition;
        return new(Machine.Cpu.Capture(), Bus.Ram.ToArray(), Via.CaptureState(), Bus.Overlay, _frameCycles, _viaClock.CpuRemainder, (uint[])_frame.Clone(), VideoAudio.CaptureAudio(), read, count, _viaClock.Line, _viaClock.LineCycle, Scc.Capture(), _viaClock.Ca2ClockRemainder, Rtc.Capture(), Keyboard.Capture(), Mouse.Capture(), Iwm.Capture());
    }
    public void Restore(MacintoshMachineSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Ram.Length != Bus.Ram.Length || snapshot.Frame.Length != _frame.Length || snapshot.Audio.Length != MacVideoAudio.SamplesPerFrame) throw new ArgumentException("Invalid Macintosh snapshot.", nameof(snapshot));
        Machine.Cpu.Restore(snapshot.Cpu); snapshot.Ram.CopyTo(Bus.Ram, 0); Via.RestoreState(snapshot.Via); if (snapshot.Scc is null) Scc.Reset(); else Scc.Restore(snapshot.Scc); if (snapshot.Rtc is null) Rtc.ResetInterface(); else Rtc.Restore(snapshot.Rtc); if (snapshot.Keyboard is null) Keyboard.Reset(); else Keyboard.Restore(snapshot.Keyboard); if (snapshot.Mouse is null) Mouse.Reset(); else Mouse.Restore(snapshot.Mouse); if (snapshot.Iwm is null) Iwm.Reset(); else Iwm.Restore(snapshot.Iwm); Bus.SyncRtcLines(); _viaClock.RestoreRemainder(snapshot.ViaClockRemainder); _viaClock.RestoreCa2ClockRemainder(snapshot.Ca2ClockRemainder); _viaClock.RestoreRaster(snapshot.RasterLine, snapshot.RasterCycle); _frameCycles = snapshot.FrameCycles; snapshot.Frame.CopyTo(_frame, 0); VideoAudio.RestoreAudio(snapshot.Audio, snapshot.AudioRead, snapshot.AudioCount); Bus.SetOverlay(snapshot.Overlay); Bus.UpdateInterrupt();
    }
    public void Reset() { _diskSpeed.Reset(); Drive.SetPwmRpm(MacDiskSpeed.IdleRpm); ExternalDrive.SetPwmRpm(MacDiskSpeed.IdleRpm); Bus.Reset(); Scc.Reset(); Keyboard.Reset(); Machine.Reset(); Mouse.Reset(); _frameCycles = 0; }
}
