using WpfApp4.Emu.Devices.Nes;

namespace WpfApp4.Emu.Machines.Nes;

/// <summary>
/// The cycle-stealing DMA of the 2A03: OAM DMA ($4014) and DMC sample fetches, and their overlap. Sources: nesdev wiki "DMA",
/// "APU DMC", "Controller reading" (DPCM glitch), "CPU memory map".
/// </summary>
/// <remarks>
/// Hardware: the DMA unit pulls RDY low; the CPU stops on its next read cycle (a write cycle runs on), repeating that read, and
/// the DMA uses the bus until it is done; then the CPU repeats the read once more. Here the halt is done inside
/// <see cref="NesBus.Read"/>: when a request is pending, the stolen cycles run through the bus before the CPU's own read, so the
/// CPU core never sees RDY and <c>Step()</c> keeps working (the Rdy line of <c>Cpu6502</c> would stall only read cycles and loop
/// forever inside an instruction). The cycle sequence is the one documented on nesdev: a halt cycle that reads the CPU's address,
/// then dummy and alignment cycles that read it again, DMA reads on get cycles (even APU cycle count) and OAM writes on put
/// cycles; the DMC has priority on a get cycle and the OAM DMA then spends one alignment cycle.
/// </remarks>
public sealed class NesDma
{
    private readonly NesBus _bus;
    private bool _oamPending;
    private byte _oamPage;

    internal NesDma(NesBus bus) => _bus = bus;

    /// <summary>CPU cycles stolen from the CPU since power on (OAM and DMC DMA together).</summary>
    public long StolenCycles { get; private set; }

    /// <summary>OAM DMA transfers done.</summary>
    public long OamTransfers { get; private set; }

    /// <summary>DMC sample bytes fetched.</summary>
    public long DmcFetches { get; private set; }

    /// <summary>True when a transfer is waiting for the CPU's next read cycle.</summary>
    public bool OamPending => _oamPending;

    /// <summary>
    /// Saves or loads the DMA state. A transfer runs inside one bus read, so between CPU instructions the only state is a pending
    /// $4014 request (and the counters); a DMC request lives in the APU.
    /// </summary>
    internal void SyncState(NesStateIo io)
    {
        io.Sync(ref _oamPending);
        io.Sync(ref _oamPage);
        long stolen = StolenCycles;
        io.Sync(ref stolen);
        StolenCycles = stolen;
        long transfers = OamTransfers;
        io.Sync(ref transfers);
        OamTransfers = transfers;
        long fetches = DmcFetches;
        io.Sync(ref fetches);
        DmcFetches = fetches;
    }

    /// <summary>$4014 write: the transfer of page <paramref name="page"/> starts at the next CPU read cycle (the last write wins).</summary>
    internal void RequestOam(byte page)
    {
        _oamPending = true;
        _oamPage = page;
    }

    internal void Reset() => _oamPending = false;

    /// <summary>
    /// Runs every DMA cycle that is due in front of a CPU read of <paramref name="readAddress"/>. Called with at least one request pending.
    /// Port of the sequence documented on nesdev; the structure follows what the DMA unit does cycle by cycle:
    /// a get cycle serves the DMC if it is ready (halt and dummy cycles done), else the OAM read, else it is an alignment cycle;
    /// a put cycle writes the OAM byte read before, else it is an alignment cycle.
    /// </summary>
    // perf-reviewed 2026-12-11: allocation-free (locals, one byte per cycle through the bus); nothing runs while idle: the bus pays one
    // bool test per Read and one per RunDevices. NesPerformanceBenchmarkTests, Release, best of 5 x 120 frames, 3-4 invocations each,
    // other agents building (noisy): DMA hooks removed 1.17 / 2.27 / 2.63 ms/frame (rendering off / background / background + 64
    // sprites), with them 1.14 / 2.35 / 2.75: within the noise (+-5%). A transfer is 513-514 full bus cycles (about 5 ns each as a
    // normal cycle), so a frame with one OAM DMA costs about 3 us more.
    // perf-todo: a transfer goes through the full per-cycle bus path; a batched copy while no device needs the clock (rendering off) could skip it.
    internal void Run(ushort readAddress)
    {
        var apu = _bus.Apu;
        bool dmc = apu.DmcDmaPending;
        bool oam = _oamPending;
        if (!dmc && !oam)
        {
            return; // the request was cancelled (a $4015 write stopped the sample)
        }

        bool needHalt = false; // set again when a DMC request arrives during the transfer
        bool needDummy = dmc;
        // Two reads in a row from $4016/$4017 clock the controller once per contiguous access on the NES-001/AV Famicom: only the
        // halt cycle reads it (the CPU's own read comes after the DMA), the dummy and alignment cycles leave the pin alone.
        bool quietDummies = readAddress is 0x4016 or 0x4017;
        int oamIndex = 0;
        int oamStep = 0; // 0..511: even = read, odd = write
        byte oamValue = 0;

        // Halt cycle: the CPU's read happens on the bus (with its side effects) and is thrown away.
        _bus.DmaReadCycle(readAddress);
        StolenCycles++;

        while (dmc || oam)
        {
            bool get = (apu.CycleCount & 1) == 0;
            if (!dmc && apu.DmcDmaPending)
            {
                // A DMC request arrived during the OAM DMA: its halt and dummy cycles are served by the OAM cycles that follow.
                dmc = true;
                needHalt = true;
                needDummy = true;
            }

            if (get)
            {
                if (dmc && !needHalt && !needDummy)
                {
                    byte value = _bus.DmaReadCycle(apu.DmcDmaRequest.Address);
                    apu.CompleteDmcDma(value);
                    DmcFetches++;
                    dmc = false;
                }
                else if (oam)
                {
                    Consume(ref needHalt, ref needDummy);
                    oamValue = _bus.DmaReadCycle((ushort)((_oamPage << 8) | oamIndex));
                    oamIndex++;
                    oamStep++;
                }
                else
                {
                    Consume(ref needHalt, ref needDummy);
                    Dummy(readAddress, quietDummies);
                }
            }
            else if (oam && (oamStep & 1) != 0)
            {
                Consume(ref needHalt, ref needDummy);
                _bus.DmaOamWrite(oamValue);
                oamStep++;
                if (oamStep == 512)
                {
                    oam = false;
                    _oamPending = false;
                    OamTransfers++;
                }
            }
            else
            {
                Consume(ref needHalt, ref needDummy);
                Dummy(readAddress, quietDummies);
            }

            StolenCycles++;
        }
    }

    // A cycle used by OAM DMA while the DMC waits for its halt and dummy cycles counts for them (nesdev "DMA": overlapping DMAs).
    private static void Consume(ref bool needHalt, ref bool needDummy)
    {
        if (needHalt)
        {
            needHalt = false;
        }
        else if (needDummy)
        {
            needDummy = false;
        }
    }

    private void Dummy(ushort readAddress, bool quiet)
    {
        if (quiet)
        {
            _bus.DmaIdleCycle();
        }
        else
        {
            _bus.DmaReadCycle(readAddress);
        }
    }
}
