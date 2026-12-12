using System.Runtime.CompilerServices;

namespace WpfApp4.Emu.Devices.Nes;

/// <summary>A DMC sample fetch the 2A03 wants from the CPU bus: the address and whether it is a load or a reload.</summary>
/// <param name="Address">CPU address of the next sample byte ($8000-$FFFF).</param>
/// <param name="IsLoad">True for the load DMA after a $4015 write (halts on a get cycle); false for the reload DMA when the output unit emptied the buffer (halts on a put cycle).</param>
public readonly record struct DmcDmaRequest(ushort Address, bool IsLoad);

/// <summary>
/// Delta modulation channel of the 2A03: rate timer, output unit (8-bit shift register and 7-bit level), sample buffer and the
/// memory reader that asks the CPU bus for bytes through a DMA request. Sources: nesdev wiki "APU DMC", "DMA".
/// </summary>
/// <remarks>
/// The timer runs on APU cycles (every second CPU cycle, the put cycles of the DMA cadence) because every rate in the table is
/// even; that also fixes the phase of the reload DMA, which on hardware always halts on a put cycle. The channel exposes the
/// request instead of reading memory, since the fetch steals CPU cycles and is done by the machine (NesDma).
/// </remarks>
public sealed class DmcChannel
{
    private readonly ushort[] _rates;
    private int _rateIndex;
    private int _timer; // APU cycles until the next output unit clock
    private bool _loop;
    private bool _irqEnabled;
    private bool _irqFlag;
    private ushort _sampleAddress = 0xC000;
    private int _sampleLength = 1;
    private ushort _address = 0xC000;
    private int _bytesRemaining;
    private byte _buffer;
    private bool _bufferEmpty = true;
    private byte _shift;
    private int _bitsRemaining = 8;
    private bool _silence = true;
    private int _level;
    private int _loadDelay; // CPU cycles until the load DMA is requested after a $4015 write (0 = none)
    private bool _dmaPending;
    private bool _dmaIsLoad;

    public DmcChannel(ushort[] rates)
    {
        ArgumentNullException.ThrowIfNull(rates);
        _rates = rates;
        _timer = rates[0] / 2;
    }

    /// <summary>Output level 0-127 (the DAC value; $4011 loads it directly).</summary>
    public int Level => _level;

    /// <summary>Saves or loads the whole channel state (the rate table follows the region and is not state).</summary>
    public void SyncState(NesStateIo io)
    {
        io.Sync(ref _rateIndex);
        io.Sync(ref _timer);
        io.Sync(ref _loop);
        io.Sync(ref _irqEnabled);
        io.Sync(ref _irqFlag);
        io.Sync(ref _sampleAddress);
        io.Sync(ref _sampleLength);
        io.Sync(ref _address);
        io.Sync(ref _bytesRemaining);
        io.Sync(ref _buffer);
        io.Sync(ref _bufferEmpty);
        io.Sync(ref _shift);
        io.Sync(ref _bitsRemaining);
        io.Sync(ref _silence);
        io.Sync(ref _level);
        io.Sync(ref _loadDelay);
        io.Sync(ref _dmaPending);
        io.Sync(ref _dmaIsLoad);
    }

    /// <summary>Timer period of the current rate index in CPU cycles.</summary>
    public int Period => _rates[_rateIndex];

    public bool Loop => _loop;

    public bool IrqEnabled => _irqEnabled;

    /// <summary>The DMC interrupt flag (read as bit 7 of $4015).</summary>
    public bool IrqFlag => _irqFlag;

    /// <summary>Bytes of the sample still to fetch; non-zero reads as bit 4 of $4015.</summary>
    public int BytesRemaining => _bytesRemaining;

    public bool BufferEmpty => _bufferEmpty;

    /// <summary>The byte in the sample buffer (valid while <see cref="BufferEmpty"/> is false).</summary>
    public byte SampleBuffer => _buffer;

    /// <summary>True when the output unit is silent (no sample byte in the shift register).</summary>
    public bool Silent => _silence;

    /// <summary>True from the moment the channel wants a sample byte until <see cref="Complete"/> or a stop.</summary>
    public bool DmaPending => _dmaPending;

    public DmcDmaRequest DmaRequest => new(_address, _dmaIsLoad);

    /// <summary>Delay in CPU cycles from the $4015 write to the load request (see <see cref="Enable"/>).</summary>
    public int LoadDelayCycles => _loadDelay;

    public void WriteRegister(int register, byte value)
    {
        switch (register & 3)
        {
            case 0:
                _irqEnabled = (value & 0x80) != 0;
                _loop = (value & 0x40) != 0;
                _rateIndex = value & 0x0F;
                if (!_irqEnabled)
                {
                    _irqFlag = false; // clearing bit 7 clears the interrupt flag
                }

                break;
            case 1:
                _level = value & 0x7F; // direct load, also while the channel is idle
                break;
            case 2:
                _sampleAddress = (ushort)(0xC000 | (value << 6));
                break;
            default:
                _sampleLength = (value << 4) | 1;
                break;
        }
    }

    /// <summary>
    /// $4015 write, bit 4. Clear: no more bytes (the shift register and the buffer play out). Set: a finished sample restarts;
    /// with an empty buffer the load DMA follows. <paramref name="loadDelay"/> is the CPU cycles until it is requested.
    /// </summary>
    public void Enable(bool enabled, int loadDelay)
    {
        if (!enabled)
        {
            _bytesRemaining = 0;
            _loadDelay = 0;
            _dmaPending = false; // an aborted request costs nothing here (nesdev: a one-cycle aborted DMA, not modelled)
            return;
        }

        if (_bytesRemaining == 0)
        {
            _address = _sampleAddress;
            _bytesRemaining = _sampleLength;
        }

        if (_bufferEmpty && !_dmaPending)
        {
            _loadDelay = loadDelay;
        }
    }

    /// <summary>One CPU cycle: counts down the load request that follows a $4015 write.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ClockCpuCycle()
    {
        if (_loadDelay != 0 && --_loadDelay == 0 && _bufferEmpty && _bytesRemaining > 0)
        {
            _dmaPending = true;
            _dmaIsLoad = true;
        }
    }

    /// <summary>One APU cycle (every second CPU cycle): the rate timer and the output unit.</summary>
    // perf-reviewed 2026-12-11: fields only, no allocation; the common path is one decrement and a compare per APU cycle (measured with
    // the whole loop in Apu2A03: within the +-5% noise of NesPerformanceBenchmarkTests, 1.17 -> 1.14 ms/frame best of runs).
    // perf-todo: the timer could be skipped in bulk while the channel is silent with an empty buffer (it only moves the reload phase).
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ClockApuCycle()
    {
        if (--_timer > 0)
        {
            return;
        }

        _timer = _rates[_rateIndex] / 2;
        if (!_silence)
        {
            if ((_shift & 1) != 0)
            {
                if (_level <= 125)
                {
                    _level += 2;
                }
            }
            else if (_level >= 2)
            {
                _level -= 2;
            }
        }

        _shift >>= 1;
        if (--_bitsRemaining == 0)
        {
            _bitsRemaining = 8;
            if (_bufferEmpty)
            {
                _silence = true;
            }
            else
            {
                _silence = false;
                _shift = _buffer;
                _bufferEmpty = true;
                if (_bytesRemaining > 0 && !_dmaPending)
                {
                    _dmaPending = true;
                    _dmaIsLoad = false;
                }
            }
        }
    }

    /// <summary>The CPU bus delivered the requested byte: fill the buffer, advance the reader, loop or raise the interrupt at the end.</summary>
    public void Complete(byte value)
    {
        _buffer = value;
        _bufferEmpty = false;
        _dmaPending = false;
        _address = _address == 0xFFFF ? (ushort)0x8000 : (ushort)(_address + 1); // nesdev: wraps to $8000
        if (--_bytesRemaining == 0)
        {
            if (_loop)
            {
                _address = _sampleAddress;
                _bytesRemaining = _sampleLength;
            }
            else if (_irqEnabled)
            {
                _irqFlag = true;
            }
        }
    }

    public void ClearIrq() => _irqFlag = false;

    /// <summary>Reset button: like $4015 = 0 (nesdev "APU Power Up"); the level and the shift register are kept.</summary>
    public void Reset()
    {
        _bytesRemaining = 0;
        _loadDelay = 0;
        _dmaPending = false;
        _irqFlag = false;
    }
}
