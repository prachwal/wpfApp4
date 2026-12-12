using System.Diagnostics.CodeAnalysis;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Devices.Nes;

namespace WpfApp4.Emu.Machines.Nes;

/// <summary>
/// CPU bus of the NES. Every CPU access is one CPU cycle: the PPU and APU are brought to the moment of the access
/// (cycle start + read or write phase), the access happens, and the clock moves to the end of the cycle.
/// Map: nesdev wiki "CPU memory map"; open bus: "Open bus behavior".
/// </summary>
// perf-reviewed 2026-12-12: controller output is sampled on the odd APU phase (AccuracyCoin TEST_ControllerStrobing passes).
// Release CPU+PPU+bus: 1.259 -> 1.306 ms/frame (120 frames, best of 5), 23.6 -> 22.8 MHz CPU, 0 B allocated. Read/Write allocate nothing (0 B over 600 frames). Whole loop
// CPU + bus + APU placeholder with the PPU stubbed out: 0.453 ms/frame (65.7 MHz CPU); with the real PPU of task 5: 0.692 ms/frame
// (43.1 MHz CPU, 1446 FPS), best of 5 runs x 120 frames. The NMI line copy added to RunDevices is part of the second figure.
// DMA (task 9): Read tests one bool before the cycle and RunDevices one more; measured with and without within the noise, see NesDma.Run.
public sealed class NesBus : IBus
{
    private readonly NesRegionTiming _timing;
    private readonly INesMapper _mapper;
    private bool _dmaPending; // a $4014 write or a DMC request waits for a read cycle
    private readonly bool _mapperClocked;
    private readonly bool _mapperWatchesRegisters;
    private byte _controllerOutput;
    private bool _controllerOutputPending;

    public NesBus(NesProfile profile, INesMapper mapper)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(mapper);
        _timing = profile.Timing;
        _mapper = mapper;
        _mapperClocked = mapper.NeedsCpuClock;
        _mapperWatchesRegisters = mapper.NeedsPpuRegisters;
        Ppu = new Ppu2C02(_timing, mapper);
        Apu = new Apu2A03(_timing, mapper);
        Dma = new NesDma(this);
    }

    /// <summary>Master clock at the start of the next CPU cycle.</summary>
    [SuppressMessage("Design", "CA1051", Justification = "Per-cycle hot state read and written by the machine and tests.")]
    public long MasterClock;

    /// <summary>Last value on the CPU data bus (what an undriven address reads back).</summary>
    [SuppressMessage("Design", "CA1051", Justification = "Per-cycle hot state read and written by the machine and tests.")]
    public byte OpenBus;

    public byte[] Ram { get; } = new byte[2048];

    public Ppu2C02 Ppu { get; }

    public Apu2A03 Apu { get; }

    /// <summary>OAM DMA and DMC DMA: the cycles they steal run inside the CPU's next read.</summary>
    public NesDma Dma { get; }

    /// <summary>Standard controllers: index 0 is read at $4016, index 1 at $4017; both are strobed by $4016.</summary>
    public NesPad[] Pads { get; } = [new NesPad(), new NesPad()];

    public Cpu6502? Cpu { get; set; }

    /// <summary>The cartridge mapper (an empty slot is a <see cref="NullMapper"/>).</summary>
    internal INesMapper Mapper => _mapper;

    /// <summary>
    /// Saves or loads the state of the bus and everything on it except the CPU and the mapper: clock, open bus, RAM, the halt request
    /// flag, PPU, APU, DMA and both pads.
    /// </summary>
    internal void SyncState(NesStateIo io)
    {
        io.Sync(ref MasterClock);
        io.Sync(ref OpenBus);
        io.Sync(Ram);
        io.Sync(ref _dmaPending);
        io.Sync(ref _controllerOutput);
        io.Sync(ref _controllerOutputPending);
        Ppu.SyncState(io);
        Apu.SyncState(io);
        Dma.SyncState(io);
        foreach (NesPad pad in Pads)
        {
            if (io.IsReading)
            {
                var state = new byte[4];
                io.Sync(state);
                pad.RestoreState(state);
            }
            else
            {
                io.Sync(pad.CaptureState());
            }
        }
    }

    public byte Read(uint address)
    {
        if (_dmaPending)
        {
            _dmaPending = false;
            Cpu?.NotifyRdyStall(); // the DMA unit holds this CPU read through RDY; some NMOS opcodes sample it before writing
            Dma.Run((ushort)address); // the halted cycles; the read below is the CPU's own, repeated after them
        }

        return ReadCycle(address);
    }

    private byte ReadCycle(uint address)
    {
        long start = MasterClock;
        ushort a = (ushort)address;
        RunDevices(start + _timing.ReadPhase);
        if (_controllerOutputPending && (Apu.CycleCount & 1) != 0)
        {
            ApplyControllerOutput();
        }

        byte value;
        if (a < 0x2000)
        {
            value = Ram[a & 0x7FF];
        }
        else if (a < 0x4000)
        {
            value = Ppu.ReadRegister(a & 7);
        }
        else if (a == 0x4015)
        {
            // The APU answers on the internal bus: the external latch keeps its value.
            byte status = Apu.ReadRegister(0x4015, OpenBus);
            EndCycle(start);
            return status;
        }
        else if (a == 0x4016 || a == 0x4017)
        {
            // Pad data in bit 0, bits 1-4 read 0, bits 5-7 are the open bus latch (nesdev "Standard controller").
            byte data = Pads[a & 1].ReadBit() ? (byte)1 : (byte)0;
            value = (byte)((OpenBus & 0xE0) | data);
        }
        else if (a < 0x4020)
        {
            // $4000-$4014 are write-only and $4018-$401F are disabled: nothing drives the bus.
            value = OpenBus;
        }
        else
        {
            value = _mapper.CpuRead(a, out byte driven) ? driven : OpenBus;
        }

        OpenBus = value;
        EndCycle(start);
        return value;
    }

    public void Write(uint address, byte value)
    {
        long start = MasterClock;
        RunDevices(start + _timing.WritePhase);
        ushort a = (ushort)address;
        if (a < 0x2000)
        {
            Ram[a & 0x7FF] = value;
        }
        else if (a < 0x4000)
        {
            Ppu.WriteRegister(a & 7, value);
            if (_mapperWatchesRegisters)
            {
                _mapper.PpuRegisterWrite(a & 7, value);
            }
        }
        else if (a == 0x4016)
        {
            // OUT0 is sampled on the APU output phase. A one-cycle high can be overwritten by a low before that phase
            // reaches the controller (NESdev "Controller Reading"; AccuracyCoin "Controller Strobing").
            _controllerOutput = (byte)(value & 1);
            _controllerOutputPending = true;
        }
        else if (a == 0x4014)
        {
            Dma.RequestOam(value);
            _dmaPending = true;
        }
        else if (a < 0x4018)
        {
            Apu.WriteRegister(a, value);
        }
        else if (a >= 0x4020)
        {
            _mapper.CpuWrite(a, value);
        }

        // A write drives the data bus too.
        OpenBus = value;
        EndCycle(start);
    }

    /// <summary>A read cycle of the DMA (halt, dummy, sample or OAM fetch): a full bus cycle with the side effects of the address.</summary>
    internal byte DmaReadCycle(ushort address)
    {
        byte value = ReadCycle(address);
        Cpu?.ClockRdyStall();
        return value;
    }

    /// <summary>A DMA cycle that leaves the bus alone (the address stays selected): time passes, the open bus keeps its value.</summary>
    internal void DmaIdleCycle()
    {
        long start = MasterClock;
        RunDevices(start + _timing.ReadPhase);
        EndCycle(start);
        Cpu?.ClockRdyStall();
    }

    /// <summary>The write half of an OAM DMA pair: the byte goes to $2004 (at OAMADDR) in one bus cycle.</summary>
    internal void DmaOamWrite(byte value)
    {
        long start = MasterClock;
        RunDevices(start + _timing.WritePhase);
        Ppu.OamDmaWrite(value);
        OpenBus = value;
        EndCycle(start);
        Cpu?.ClockRdyStall();
    }

    private void EndCycle(long start)
    {
        MasterClock = start + _timing.CpuDivisor;
        if (_mapperClocked)
        {
            _mapper.CpuClock(); // once per CPU cycle, DMA cycles included
        }

        RunDevices(MasterClock);
        if (_controllerOutputPending && (Apu.CycleCount & 1) != 0)
        {
            ApplyControllerOutput();
        }
    }

    private void ApplyControllerOutput()
    {
        bool level = _controllerOutput != 0;
        Pads[0].Strobe(level);
        Pads[1].Strobe(level);
        _controllerOutputPending = false;
    }

    private void RunDevices(long masterClock)
    {
        Ppu.RunTo(masterClock);
        Apu.RunTo(masterClock);
        if (Apu.DmcDmaPending)
        {
            _dmaPending = true; // the halt waits for the CPU's next read cycle
        }

        // The CPU samples the NMI line at the start of every cycle; what the PPU leaves here is what it sees.
        var cpu = Cpu;
        if (cpu is not null)
        {
            cpu.NmiLine = Ppu.NmiLine;
            // IRQ is a level: the sum of the APU (frame, DMC) and the mapper (nesdev "IRQ").
            cpu.SetIrq(Apu.IrqLine || _mapper.IrqLine);
        }
    }

    /// <summary>Moves the clock forward without CPU activity (the rest of the reset sequence); devices run to the new time.</summary>
    public void AdvanceTo(long masterClock)
    {
        if (masterClock > MasterClock)
        {
            MasterClock = masterClock;
            RunDevices(masterClock);
        }
    }

    /// <summary>Reads RAM or the cartridge without a bus cycle and without side effects (for tests and the debugger); 0 elsewhere.</summary>
    public byte Peek(ushort address)
    {
        if (address < 0x2000)
        {
            return Ram[address & 0x7FF];
        }

        return address >= 0x4020 && _mapper.CpuPeek(address, out byte value) ? value : (byte)0;
    }
}
