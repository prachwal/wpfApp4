namespace WpfApp4.Emu.Machines.Macintosh;

public sealed record MacSonyDriveSnapshot(int Cylinder, bool DirectionOut, bool MotorOn, int BitPosition, bool DiskChanged, double PwmRpm = MacDiskSpeed.IdleRpm);

/// <summary>
/// Internal Sony 3.5" GCR drive. A register is picked by CA0-CA2 and SEL (VIA PA5); the 1-bit answer goes to IWM status bit 7
/// and a rising LSTRB executes a command (step, direction, motor, eject). Behaviour: MAME floppy.cpp <c>mac_floppy_device</c>
/// (secondary source). The IWM writes the bit stream under the head through <see cref="WriteBit"/>; a track written to is read back into the
/// image (<see cref="MacTrack.Decode"/>) when the write ends, the head moves, the disk is taken out or <see cref="FlushWrites"/> is called.
/// </summary>
public sealed class MacSonyDrive
{
    private static readonly int[] Rpm = [394, 429, 472, 525, 590];
    private MacDiskImage? _image;
    private byte[]? _bits;
    private int _bitsTrack = -1, _bitsSide = -1, _position;
    private bool _directionOut, _changed = true, _dirty;
    private double _pwmRpm = MacDiskSpeed.IdleRpm;

    public MacSonyDrive(int sides) => Sides = sides is 1 or 2 ? sides : throw new ArgumentOutOfRangeException(nameof(sides));

    /// <summary>Heads of the drive: 1 for the 400K drive of the 128K/512K, 2 for the 800K drive of the Plus.</summary>
    public int Sides { get; }
    public int Cylinder { get; private set; }
    public bool MotorOn { get; private set; }
    public MacDiskImage? Image => _image;
    public bool Spinning => MotorOn && _image is not null;

    /// <summary>Spindle speed set by the ROM through the pulse width, for both drives: the Plus ROM tunes the 800K drive per zone the same way (it fails the format with error -79 when the speed does not follow).</summary>
    public void SetPwmRpm(double rpm) => _pwmRpm = rpm;

    /// <summary>One bit cell in thousandths of a CPU cycle: 2 us at the zone's nominal speed, longer when the spindle turns slower.</summary>
    public long CellMilliCycles => (long)(15_667 * Rpm[Math.Min(Cylinder / 16, 4)] / Math.Max(_pwmRpm, 100));

    /// <summary>The write-protect tab of the inserted disk (drive register 9 reads high when the disk can be written).</summary>
    public bool WriteProtected { get; private set; }
    public event Action? DiskChanged;

    public void Insert(MacDiskImage image, bool writeProtected = false)
    {
        ArgumentNullException.ThrowIfNull(image);
        FlushWrites();
        _image = image; WriteProtected = writeProtected; _changed = true; _bits = null; _bitsTrack = -1;
        DiskChanged?.Invoke();
    }

    public void Eject()
    {
        if (_image is null) return;
        FlushWrites();
        _image = null; WriteProtected = false; _changed = true; _bits = null; _bitsTrack = -1;
        DiskChanged?.Invoke();
    }

    /// <summary>Answer of drive register <paramref name="reg"/> (bits CA0, CA1, CA2, SEL); true is a high sense line.</summary>
    public bool Sense(int reg)
    {
        switch (reg & 15)
        {
            case 0x0: return _directionOut;
            case 0x1: return true;                         // step finished (no settle delay modelled)
            case 0x2: return !MotorOn;                     // low while the motor runs
            case 0x3: return _changed;
            case 0x6: return Sides == 2;
            case 0x8: return _image is null;               // no disk in place
            case 0x9: return !WriteProtected;
            case 0xA: return Cylinder != 0;                // not on track 0
            case 0xB: { if (!Spinning) return false; int count = MacTrack.BitCount(Cylinder); return _position % (count / 60) < count / 120; } // tachometer: 60 periods (120 inversions) a turn, high for the first half (MAME: 3333334 of 200000000 position units)
            case 0xE: return !Spinning;                    // not ready
            default: return false;                         // RdData lines, MFM, Superdrive, "no drive" and "HD" read low
        }
    }

    /// <summary>Executes the command of a rising LSTRB; <paramref name="reg"/> is CA0-CA2 plus SEL.</summary>
    public void Command(int reg)
    {
        switch (reg & 15)
        {
            case 0x0: _directionOut = false; break;        // step towards a higher track
            case 0x4: _directionOut = true; break;
            case 0x1: FlushWrites(); Cylinder = Math.Clamp(Cylinder + (_directionOut ? -1 : 1), 0, 79); _bitsTrack = -1; break;
            case 0x2: MotorOn = true; break;
            case 0x6: MotorOn = false; break;
            case 0x7: Eject(); break;
            case 0xC: _changed = false; break;
        }
    }

    /// <summary>Turns the disk by <paramref name="cells"/> bit cells without reading them.</summary>
    public void Skip(int cells) { int count = MacTrack.BitCount(Cylinder); _position = (int)((_position + (long)cells) % count); }

    /// <summary>Turns the disk by one cell and returns the bit under the head of <paramref name="side"/> (false where nothing is written).</summary>
    public bool NextBit(int side)
    {
        int count = MacTrack.BitCount(Cylinder);
        if (++_position >= count) _position = 0;
        EnsureBits(side);
        return _bits is not null && (_bits[_position >> 3] & (0x80 >> (_position & 7))) != 0;
    }

    /// <summary>True when the head of <paramref name="side"/> can change the disk: a disk without a write-protect tab is in.</summary>
    public bool CanWrite(int side) => _image is not null && !WriteProtected && side < _image.Sides && side < Sides;

    /// <summary>
    /// Turns the disk by one cell and writes it: a flux change (bit 1) or none (bit 0). Nothing changes on a protected disk or
    /// an absent side; the disk still turns.
    /// </summary>
    public void WriteBit(int side, bool fluxChange)
    {
        int count = MacTrack.BitCount(Cylinder);
        if (++_position >= count) _position = 0;
        if (!CanWrite(side)) return;
        EnsureBits(side);
        byte mask = (byte)(0x80 >> (_position & 7));
        ref byte cell = ref _bits![_position >> 3];
        if (((cell & mask) != 0) == fluxChange) return;
        if (fluxChange) cell |= mask; else cell &= (byte)~mask;
        _dirty = true;
    }

    /// <summary>Reads the bits written on the current track back into the disk image (a no-op if nothing was written).</summary>
    public void FlushWrites()
    {
        if (!_dirty) return;
        _dirty = false;
        if (_image is not null && _bits is not null && _bitsTrack >= 0) MacTrack.Decode(_bits, MacTrack.BitCount(_bitsTrack), _image, _bitsTrack, _bitsSide);
    }

    private void EnsureBits(int side)
    {
        if (_bitsTrack == Cylinder && _bitsSide == side) return;
        FlushWrites();
        _bits = _image is not null && side < _image.Sides && side < Sides ? MacTrack.Build(_image, Cylinder, side) : null;
        _bitsTrack = Cylinder; _bitsSide = side;
    }

    public void Reset() { MotorOn = false; }
    public MacSonyDriveSnapshot Capture() => new(Cylinder, _directionOut, MotorOn, _position, _changed, _pwmRpm);

    public void Restore(MacSonyDriveSnapshot s)
    {
        ArgumentNullException.ThrowIfNull(s);
        FlushWrites();
        Cylinder = Math.Clamp(s.Cylinder, 0, 79); _directionOut = s.DirectionOut; MotorOn = s.MotorOn; _changed = s.DiskChanged; _pwmRpm = s.PwmRpm > 0 ? s.PwmRpm : MacDiskSpeed.IdleRpm;
        _position = Math.Clamp(s.BitPosition, 0, MacTrack.BitCount(Cylinder) - 1); _bitsTrack = -1;
    }
}
