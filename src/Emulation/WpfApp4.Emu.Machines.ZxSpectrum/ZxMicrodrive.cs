namespace WpfApp4.Emu.Machines.ZxSpectrum;

/// <summary>
/// One Microdrive. Behaviour follows Fuse (peripherals/if1.c): the tape advances with CPU accesses,
/// not with time. ponytail: no real-time loop (about 8–10 s on hardware), media errors or stretching.
/// </summary>
internal sealed class ZxMicrodrive
{
    private const int HeaderLength = 15;
    private const int RecordLength = 15 + 512 + 1;
    private const int PollsPerPhase = 15;

    private int _head;
    private int _transferred;
    private int _maxBytes = HeaderLength;
    private int _gap = PollsPerPhase;
    private int _sync = PollsPerPhase;
    private byte _last = 0xFF;

    public ZxMdrCartridge? Cartridge { get; private set; }

    public bool MotorOn { get; set; }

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

        // ponytail: read only until writing is implemented, so every cartridge reports write protection.
        return (byte)(status & 0xFE);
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
