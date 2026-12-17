namespace WpfApp4.Emu.Machines.ZxSpectrum;

public sealed record ZxMicrodriveState(ZxMdrState? Cartridge, bool MotorOn, int Head, int Transferred,
    int MaxBytes, int Gap, int Sync, byte Last);

/// <summary>
/// One Microdrive. Behaviour follows Fuse (peripherals/if1.c): the tape advances with CPU accesses,
/// not with time. ponytail: no real-time loop (about 8–10 s on hardware), media errors or stretching.
/// </summary>
internal sealed class ZxMicrodrive
{
    private const int HeaderLength = 15;
    private const int RecordLength = 15 + 512 + 1;
    private const int PollsPerPhase = 15;

    // Ten $00 and two $FF come before the data of a block and are not stored in the image.
    private const int PreambleZeros = 10;
    private const int PreambleLength = 12;

    private int _head;
    private int _transferred;
    private int _maxBytes = HeaderLength;
    private int _gap = PollsPerPhase;
    private int _sync = PollsPerPhase;
    private byte _last = 0xFF;

    public ZxMdrCartridge? Cartridge { get; private set; }

    public bool MotorOn { get; set; }

    public ZxMicrodriveState CaptureState() => new(Cartridge?.CaptureState(), MotorOn, _head, _transferred, _maxBytes, _gap, _sync, _last);

    public void RestoreState(ZxMicrodriveState state)
    {
        ZxMdrCartridge? cartridge = state.Cartridge is null ? null : ZxMdrCartridge.RestoreState(state.Cartridge);
        if (state.Head < 0 || state.Head >= (cartridge?.Data.Length ?? 1) || state.Transferred < 0
            || state.MaxBytes is not (HeaderLength or RecordLength) || state.Gap is < 0 or > PollsPerPhase
            || state.Sync is < 0 or > PollsPerPhase)
            throw new InvalidDataException("Invalid Microdrive head state.");
        Cartridge = cartridge;
        MotorOn = state.MotorOn;
        (_head, _transferred, _maxBytes, _gap, _sync, _last) =
            (state.Head, state.Transferred, state.MaxBytes, state.Gap, state.Sync, state.Last);
    }

    public void Insert(ZxMdrCartridge? cartridge)
    {
        Cartridge = cartridge;
        Rewind();
    }

    public void Reset()
    {
        MotorOn = false;
        Rewind();
    }

    /// <summary>Control port read: GAP and SYNC (bits 2 and 1) and write protect (bit 0), all active low.</summary>
    public byte ReadStatus()
    {
        if (!MotorOn || Cartridge is null)
        {
            return 0xFF;
        }

        byte status = 0xFF;
        if (CurrentPreamble() == ZxMdrCartridge.Formatted)
        {
            if (_gap > 0)
            {
                _gap--;
            }
            else
            {
                status &= 0xF9;
                if (_sync > 0)
                {
                    _sync--;
                }
                else
                {
                    _gap = PollsPerPhase;
                    _sync = PollsPerPhase;
                }
            }
        }

        return Cartridge.IsWriteProtected ? (byte)(status & 0xFE) : status;
    }

    public void WriteData(byte value)
    {
        if (!MotorOn || Cartridge is null)
        {
            return;
        }

        bool writable = !Cartridge.IsWriteProtected;
        if (writable)
        {
            TrackPreamble(value);
        }

        if (_transferred >= PreambleLength && _transferred < _maxBytes + PreambleLength)
        {
            // A protected tape moves under the head but nothing is recorded.
            if (writable)
            {
                Cartridge.Data[_head] = value;
                Cartridge.IsModified = true;
            }

            AdvanceHead();
        }

        _transferred++;
    }

    private ref byte CurrentPreamble()
    {
        byte[] preambles = _maxBytes == HeaderLength ? Cartridge!.HeaderPreambles : Cartridge!.RecordPreambles;
        return ref preambles[_head / ZxMdrCartridge.SectorLength];
    }

    // A block gets its sync signal only once the whole preamble has been written in front of it.
    private void TrackPreamble(byte value)
    {
        if (_transferred > PreambleLength)
        {
            return;
        }

        ref byte count = ref CurrentPreamble();
        if (_transferred == 0 && value == 0x00)
        {
            count = 1;
        }
        else if (_transferred > 0 && _transferred < PreambleZeros && value == 0x00)
        {
            count++;
        }
        else if (_transferred >= PreambleZeros && _transferred < PreambleLength && value == 0xFF)
        {
            count++;
        }
        else if (_transferred == PreambleLength && count == PreambleLength)
        {
            count = ZxMdrCartridge.Formatted;
        }
    }

    public byte ReadData()
    {
        if (!MotorOn || Cartridge is null)
        {
            return 0xFF;
        }

        if (_transferred < _maxBytes)
        {
            _last = Cartridge.Data[_head];
            AdvanceHead();
        }

        _transferred++;
        return _last;
    }

    /// <summary>After any control port access the head moves on to the next header or record start.</summary>
    public void AlignToBlock()
    {
        if (Cartridge is null)
        {
            return;
        }

        while (_head % ZxMdrCartridge.SectorLength is not (0 or HeaderLength))
        {
            AdvanceHead();
        }

        _transferred = 0;
        _maxBytes = _head % ZxMdrCartridge.SectorLength == 0 ? HeaderLength : RecordLength;
    }

    private void Rewind()
    {
        _head = 0;
        _transferred = 0;
        _maxBytes = HeaderLength;
        _gap = PollsPerPhase;
        _sync = PollsPerPhase;
        _last = 0xFF;
    }

    private void AdvanceHead()
    {
        _head++;
        if (_head >= Cartridge!.Data.Length)
        {
            _head = 0;
        }
    }
}
