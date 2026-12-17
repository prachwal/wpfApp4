using WpfApp4.Emu.Devices.TexasInstruments;
using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Machines.MegaDrive;

public sealed record MegaDriveMachineSnapshot(CpuSnapshot MainCpu, CpuSnapshot Z80Cpu, MegaDriveBusSnapshot Bus,
    MegaDriveVdpSnapshot Vdp, Sn76489Snapshot Psg, Ym2612Snapshot Ym, byte[] Z80Ram, long Z80Phase, bool Z80ResetReleased,
    long Z80VblankPulseRemaining, bool Z80VblankPendingObserved);

public sealed class MegaDriveMachine : IMachineFrameDisplay
{
    private readonly uint[] _frame = new uint[MegaDriveVdp.Width * MegaDriveVdp.Height];
    private long _frameVersion;

    private MegaDriveMachine(Machine machine, MegaDriveBus bus, MegaDriveZ80Bus z80Bus, MegaDriveClock clock)
    { Machine = machine; Bus = bus; Z80Bus = z80Bus; Clock = clock; }

    public Machine Machine { get; }
    public MegaDriveBus Bus { get; }
    public MegaDriveZ80Bus Z80Bus { get; }
    public MegaDriveClock Clock { get; }
    public MegaDriveProfile Profile => Bus.Profile;
    public int Columns => 0;
    public int Rows => 0;
    public ReadOnlySpan<byte> TextCells => ReadOnlySpan<byte>.Empty;
    public (int Width, int Height) FrameSize => (MegaDriveVdp.Width, MegaDriveVdp.Height);
    public long FrameVersion => _frameVersion;

    public static MegaDriveMachine Create(MegaDriveProfile profile, byte[]? cartridge = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var vdp = new MegaDriveVdp();
        var psg = new Sn76489Psg();
        var bus = new MegaDriveBus(vdp, psg, profile);
        if (cartridge is not null) bus.InsertCartridge(cartridge);
        var z80Bus = new MegaDriveZ80Bus(bus);
        var ym = new Ym2612();
        z80Bus.Ym = ym;
        var z80 = new CpuZ80(z80Bus, z80Bus);
        bus.Z80MemoryRead = z80Bus.ReadDirect;
        bus.Z80MemoryWrite = z80Bus.WriteDirect;
        var m68k = new Cpu68000(bus);
        var clock = new MegaDriveClock(profile, bus, vdp, psg, ym, z80, m68k);
        var machine = new Machine(m68k, bus, [clock], new MachineTiming(profile.CpuClockHz), continueWhenHalted: true);
        return new MegaDriveMachine(machine, bus, z80Bus, clock);
    }

    public void Reset() => Machine.Reset();

    public MegaDriveMachineSnapshot Capture() => new(Machine.Cpu.Capture(), Clock.Z80.Capture(), Bus.Capture(),
        Bus.Vdp.Capture(), Bus.Psg.Capture(), Clock.Ym.Capture(), (byte[])Z80Bus.Ram.Clone(), Clock.Z80Phase, Clock.WasResetReleased,
        Clock.Z80VblankPulseRemaining, Clock.Z80VblankPendingObserved);

    public void Restore(MegaDriveMachineSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Z80Ram.Length != Z80Bus.Ram.Length) throw new ArgumentException("Invalid Z80 RAM snapshot.", nameof(snapshot));
        Bus.Restore(snapshot.Bus);
        Bus.Vdp.Restore(snapshot.Vdp);
        Bus.Psg.Restore(snapshot.Psg);
        Clock.Ym.Restore(snapshot.Ym);
        snapshot.Z80Ram.CopyTo(Z80Bus.Ram, 0);
        Clock.Z80Phase = snapshot.Z80Phase;
        Clock.WasResetReleased = snapshot.Z80ResetReleased;
        Clock.Z80VblankPulseRemaining = snapshot.Z80VblankPulseRemaining;
        Clock.Z80VblankPendingObserved = snapshot.Z80VblankPendingObserved;
        Machine.Cpu.Restore(snapshot.MainCpu);
        Clock.Z80.Restore(snapshot.Z80Cpu);
        Clock.SyncAfterRestore(Bus.Vdp.VblankCount);
        ((Cpu68000)Machine.Cpu).SetInterruptLevel(Bus.InterruptLevel);
    }

    public long CopyFrameTo(Span<uint> argb)
    {
        if (argb.Length != _frame.Length) throw new ArgumentException("Frame must be 320x240 pixels.", nameof(argb));
        Bus.Vdp.Frame.CopyTo(_frame);
        _frame.CopyTo(argb);
        return ++_frameVersion;
    }
}

/// <summary>Converts 68000 cycles to the shared master clock and clocks the VDP, PSG and Z80.</summary>
public sealed class MegaDriveClock : IDevice, IAudioStreamAvailability
{
    private readonly MegaDriveProfile _profile;
    private readonly MegaDriveBus _bus;
    private readonly MegaDriveVdp _vdp;
    private readonly Sn76489Psg _psg;
    private readonly Ym2612 _ym;
    private readonly Cpu68000 _m68k;
    private bool _wasZ80ResetReleased;
    private long _observedVblankCount;
    public long Z80VblankPulseRemaining { get; internal set; }
    public bool Z80VblankPendingObserved { get; internal set; }
    public bool Z80VblankIrqAsserted => Z80VblankPulseRemaining > 0;

    internal MegaDriveClock(MegaDriveProfile profile, MegaDriveBus bus, MegaDriveVdp vdp, Sn76489Psg psg, Ym2612 ym, CpuZ80 z80, Cpu68000 m68k)
    {
        _profile = profile; _bus = bus; _vdp = vdp; _psg = psg; _ym = ym; Z80 = z80; _m68k = m68k;
        Z80.InterruptAcknowledged += OnZ80InterruptAcknowledged;
    }

    public string Name => "Mega Drive shared clock";
    public bool HasAudioStream => true;
    public int SampleRate => Ym.SampleRate;
    public CpuZ80 Z80 { get; }
    public Ym2612 Ym => _ym;
    public long Z80Phase { get; internal set; }
    internal bool WasResetReleased { get => _wasZ80ResetReleased; set => _wasZ80ResetReleased = value; }
    public void Reset()
    {
        Z80Phase = 0; _wasZ80ResetReleased = false; _observedVblankCount = 0; Z80VblankPulseRemaining = 0; Z80VblankPendingObserved = false; Z80.Reset();
        _bus.Reset(); _vdp.Reset(); _psg.Reset(); _ym.Reset();
    }

    internal void SyncAfterRestore(long vblankCount)
    {
        _observedVblankCount = vblankCount;
        Z80.SetIrq(Z80VblankIrqAsserted);
    }

    private void OnZ80InterruptAcknowledged()
    {
        if (Z80VblankPulseRemaining > 0)
        {
            Z80VblankPulseRemaining = 0;
            Z80.SetIrq(false);
        }
    }

    // perf-reviewed 2026-12-08: Release best-of-5, 25k 68k cycles = 2.994 ms, 0 B allocated after three-frame warmup; integer phases preserve clock ratios.
    public void Advance(long cycles)
    {
        if (cycles <= 0) return;
        long masterTicks = cycles * MegaDriveProfile.CpuClockDivisor;
        long dmaWordsBefore = _vdp.Dma68kWordsProcessed;
        _vdp.Advance(masterTicks, _profile);
        bool vblankPending = _vdp.VerticalInterruptPending;
        long vblankCount = _vdp.VblankCount;
        if ((vblankPending && !Z80VblankPendingObserved) || vblankCount != _observedVblankCount)
        {
            Z80VblankPulseRemaining = 2573;
            Z80.SetIrq(true);
        }
        Z80VblankPendingObserved = vblankPending;
        _observedVblankCount = vblankCount;
        // Memory-to-VDP transfers consume the 68k bus. Fill/copy DMA use only VDP memory.
        // One CPU cycle per transferred word is an explicit approximate arbitration cost.
        long dmaWords = _vdp.Dma68kWordsProcessed - dmaWordsBefore;
        if (dmaWords > 0) _bus.QueueDmaStallCycles(checked((int)dmaWords));
        _psg.Advance(masterTicks, _profile.MasterClockHz);
        _ym.Advance(masterTicks / MegaDriveProfile.CpuClockDivisor, _profile.CpuClockHz);
        _bus.AdvanceZ80BusState();
        if (!_bus.Z80ResetReleased)
        {
            if (Z80VblankPulseRemaining > 0)
            {
                Z80VblankPulseRemaining = Math.Max(0, Z80VblankPulseRemaining - masterTicks);
                if (Z80VblankPulseRemaining == 0) Z80.SetIrq(false);
            }
            if (_wasZ80ResetReleased) Z80.Reset();
            _wasZ80ResetReleased = false;
            Z80Phase = 0;
            _bus.RefreshInterrupts();
            _m68k.SetInterruptLevel(_bus.InterruptLevel);
            return;
        }
        _wasZ80ResetReleased = true;
        if (Z80VblankPulseRemaining > 0)
        {
            long pulseSlice = Math.Min(masterTicks, Z80VblankPulseRemaining);
            StepZ80(pulseSlice);
            if (Z80VblankPulseRemaining > 0)
            {
                Z80VblankPulseRemaining = Math.Max(0, Z80VblankPulseRemaining - pulseSlice);
                if (Z80VblankPulseRemaining == 0) Z80.SetIrq(false);
            }
            long remainder = masterTicks - pulseSlice;
            if (remainder > 0) StepZ80(remainder);
        }
        else
        {
            StepZ80(masterTicks);
        }
        _bus.RefreshInterrupts();
        _m68k.SetInterruptLevel(_bus.InterruptLevel);
    }

    private void StepZ80(long masterTicks)
    {
        Z80Phase += masterTicks;
        while (Z80Phase >= MegaDriveProfile.Z80ClockDivisor && !_bus.Z80BusGranted)
        {
            var step = Z80.Step();
            if (step.Cycles <= 0) break;
            Z80Phase -= step.Cycles * MegaDriveProfile.Z80ClockDivisor;
        }
    }

    public int ReadSamples(Span<short> destination)
    {
        Span<short> ym = stackalloc short[512];
        Span<short> psg = stackalloc short[512];
        int total = 0;
        while (total < destination.Length)
        {
            int requested = Math.Min(512, destination.Length - total);
            int ymCount = Ym.ReadSamples(ym[..requested]);
            int psgCount = _psg.ReadSamples(psg[..requested]);
            int available = Math.Max(ymCount, psgCount);
            if (available == 0) break;
            for (int i = 0; i < available; i++)
            {
                int sample = (i < ymCount ? ym[i] : 0) + (i < psgCount ? psg[i] : 0);
                destination[total + i] = (short)Math.Clamp(sample, short.MinValue, short.MaxValue);
            }
            total += available;
        }
        return total;
    }
}

/// <summary>Z80 memory and I/O view: private 8 KiB RAM, banked cartridge window and PSG port.</summary>
public sealed class MegaDriveZ80Bus : IBus, IPortBus
{
    private readonly MegaDriveBus _mainBus;
    public MegaDriveZ80Bus(MegaDriveBus mainBus) => _mainBus = mainBus;
    public byte[] Ram { get; } = new byte[0x2000];
    public Ym2612? Ym { get; set; }
    public byte Read(uint address) => ReadDirect(address & 0xFFFF);
    public void Write(uint address, byte value) => WriteDirect(address & 0xFFFF, value);
    public byte ReadDirect(uint address)
    {
        if (address < 0x4000) return Ram[address & 0x1FFF];
        if (address >= 0x8000) return _mainBus.ReadZ80Memory((ushort)address);
        return (address & 0xE000) == 0x4000 ? Ym?.ReadStatus((int)((address >> 1) & 1)) ?? (byte)0xFF : (byte)0xFF;
    }
    public void WriteDirect(uint address, byte value)
    {
        if (address < 0x4000) Ram[address & 0x1FFF] = value;
        else if (address is >= 0x6000 and < 0x6100) _mainBus.WriteZ80Memory((ushort)address, value);
        else if ((address & 0xE000) == 0x4000)
        {
            int port = (int)(address & 3), bank = port >> 1;
            if ((port & 1) == 0) Ym?.WriteAddress(bank, value); else Ym?.WriteData(bank, value);
        }
        else if (address == 0x7F11) _mainBus.Psg.Write(value);
    }
    public byte In(ushort port) => (port & 0xFF) == 0x00 ? Ym?.ReadStatus(0) ?? (byte)0xFF : (port & 0xFF) == 0x02 ? Ym?.ReadStatus(1) ?? (byte)0xFF : (byte)0xFF;
    public void Out(ushort port, byte value) { if ((port & 0xFF) == 0x11) _mainBus.Psg.Write(value); }
}
