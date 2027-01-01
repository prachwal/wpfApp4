namespace WpfApp4.Emu.Machines.Amiga;

/// <summary>
/// Floppy state. The write fields are only set once a write has started. <see cref="Track"/> is the track buffer of
/// that write, kept only while it is bound to a drive; <see cref="WriteDrive"/>, <see cref="WriteTrack"/> and
/// <see cref="WriteHash"/> (of the track as the image held it at the start) say which medium it belongs to.
/// </summary>
public sealed record AmigaFloppySnapshot(byte Control, bool MotorDf0, bool MotorDf1, int CylinderDf0, int CylinderDf1,
    bool ChangedDf0, bool ChangedDf1, int Position, uint DmaAddress, ushort Length, bool Armed, bool Writing,
    bool AwaitingSync, byte LengthWrites, ushort Sync, ushort LastWord, bool ByteReady, bool WordEqual,
    bool WriteStarted = false, int WriteStart = 0, int WriteDrive = -1, int WriteTrack = 0, ulong WriteHash = 0,
    byte[]? Track = null, uint WeakPrng = 0x9E3779B9u,
    bool MotorDf2 = false, bool MotorDf3 = false, int CylinderDf2 = 0, int CylinderDf3 = 0,
    bool ChangedDf2 = true, bool ChangedDf3 = true);

/// <summary>
/// Internal drive DF0 and external DF1 of the Amiga (Hardware Reference Manual, chapter 5): the CIA-B drive lines, the
/// CIA-A status lines, the MFM track rotation and the disk DMA on Paula's DSKPT/DSKLEN/DSKSYNC registers. The images are
/// ADF byte arrays owned by the caller, so writes are visible to it; <see cref="IsDirty"/> says one changed.
/// </summary>
// ponytail: one head position and one track buffer for the selected drive; the other drive does not keep spinning. A
// write is decoded into the image only when it completes, and a head move in between drops it.
public sealed class AmigaFloppy
{
    public const int ImageBytes = 80 * 2 * AmigaMfm.SectorsPerTrack * AmigaMfm.SectorBytes; // 901120
    /// <summary>Returned by <see cref="ScanlineTick"/>: an index pulse for CIA-B FLAG.</summary>
    public const int IndexFlag = 1;
    /// <summary>Returned by <see cref="ScanlineTick"/>: a sync word matched (DSKSYN).</summary>
    public const int SyncFlag = 2;
    /// <summary>Returned by <see cref="ScanlineTick"/>: the disk DMA ended (DSKBLK).</summary>
    public const int BlockFlag = 4;
    public const int DriveCount = 4;
    private const byte SelectDf0 = 0x08, Step = 0x01, Direction = 0x02, Side = 0x04, Motor = 0x80;
    private const byte Ready = 0x20, Track0 = 0x10, WriteProtect = 0x08, Changed = 0x04;
    private const int MaxCylinder = 79, Tracks = 2 * (MaxCylinder + 1);
    private uint _evenChipMask = AmigaProfile.ChipRamBytes - 2;

    private readonly byte[]?[] _images = new byte[DriveCount][];
    private readonly AmigaExtendedDisk?[] _extended = new AmigaExtendedDisk?[DriveCount];
    private readonly byte[]?[]?[] _weakMasks = new byte[DriveCount][][];
    private readonly bool[] _writeProtected = new bool[DriveCount], _dirty = new bool[DriveCount], _motor = new bool[DriveCount], _changed = [true, true, true, true], _wroteSincePoll = new bool[DriveCount];
    private readonly int[] _cylinder = new int[DriveCount], _mediumId = new int[DriveCount];
    private byte[] _track = new byte[AmigaMfm.TrackBytes];
    private byte[]? _activeWeakMask;
    private byte[] _chipRam = [];
    private byte _control = 0xFF, _pins = 0xFF, _lengthWrites;
    private int _connectedDrives = DriveCount;
    private int _selected = -1, _cachedDrive = -1, _cachedTrack = -1, _position, _trackWords = AmigaMfm.TrackWords;
    private int _writeStart, _writeDrive = -1, _writeMediumId = -1, _writeTrack;
    private ulong _writeHash;
    private uint _weakPrng = 0x9E3779B9u;
    private bool _spinning, _armed, _writing, _awaitingSync, _byteReady, _wordEqual, _writeStarted;
    private uint _pointer;
    private ushort _length, _sync, _lastWord;

    /// <summary>Number of drives physically connected (1..4); drives at or above this index behave as absent.</summary>
    public int ConnectedDrives
    {
        get => _connectedDrives;
        set
        {
            int clamped = Math.Clamp(value, 1, DriveCount);
            if (_connectedDrives == clamped) return;
            _connectedDrives = clamped;
            for (int drive = clamped; drive < DriveCount; drive++)
            {
                _motor[drive] = false;
            }
            if (_selected >= clamped)
            {
                _selected = -1;
                _spinning = false;
            }
            RecomputePins();
        }
    }
    /// <summary>The CIA-A PRA status pins (bits 5-2, 1 = high) of the selected drive; all high with no drive selected.</summary>
    public byte CiaAPins => _pins;
    internal bool DmaActive => _armed;
    /// <summary>The length in MFM words of the currently selected track.</summary>
    public int CurrentTrackWords => _trackWords;
    /// <summary>Raised when <see cref="CiaAPins"/> changes; the bus merges the mouse button into PA6 and sets CIA-A.</summary>
    public Action? PinsChanged { get; set; }

    internal void Attach(byte[] chipRam)
    {
        _chipRam = chipRam;
        _evenChipMask = chipRam.Length >= 2 ? (uint)(chipRam.Length - 2) : 0;
    }

    public bool HasDisk(int drive) { int d = CheckDrive(drive); return IsConnected(d) && (_images[d] is not null || _extended[d] is not null); }
    public bool IsExtendedImage(int drive) => _extended[CheckDrive(drive)] is not null;
    public static bool IsExtendedAdf(ReadOnlySpan<byte> data) => AmigaExtendedDisk.IsExtendedAdf(data);
    public static bool IsScp(ReadOnlySpan<byte> data) => AmigaScpDecoder.IsScp(data);
    public bool IsWriteProtected(int drive) => _writeProtected[CheckDrive(drive)];
    public bool IsDirty(int drive) => _dirty[CheckDrive(drive)];
    public bool IsMotorOn(int drive) { int d = CheckDrive(drive); return IsConnected(d) && _motor[d]; }
    public bool IsWriting(int drive) { int d = CheckDrive(drive); return IsConnected(d) && _selected == d && _armed && _writing; }
    public bool ConsumeWriteActivity(int drive)
    {
        int d = CheckDrive(drive);
        bool wrote = _wroteSincePoll[d] || (_selected == d && _armed && _writing);
        _wroteSincePoll[d] = false;
        return wrote;
    }
    /// <summary>The ADF of the drive (the live array, not a copy), or null when empty or extended.</summary>
    public byte[]? Image(int drive) => _images[CheckDrive(drive)];
    /// <summary>The raw image bytes of the drive (standard ADF or extended ADF), or null when empty.</summary>
    public byte[]? RawImage(int drive) { int d = CheckDrive(drive); return _images[d] ?? _extended[d]?.RawData; }
    public void ClearDirty(int drive) => _dirty[CheckDrive(drive)] = false;

    /// <summary>Makes the guest see a disk change (/CHNG low until the next step): the medium differs from what the guest had.</summary>
    public void MarkChanged(int drive)
    {
        _changed[CheckDrive(drive)] = true;
        RecomputePins();
    }

    /// <summary>
    /// Puts an ADF in the drive. /CHNG stays low until a step pulse while the disk is present. <paramref name="dirty"/> keeps
    /// the unsaved-changes flag of an image moved into a new machine (power cycle, profile change, state load).
    /// </summary>
    public void Insert(int drive, byte[] adf, bool writeProtected, bool dirty = false)
    {
        CheckDrive(drive);
        ArgumentNullException.ThrowIfNull(adf);
        if (adf.Length != ImageBytes) throw new ArgumentException("An ADF image is 901120 bytes.", nameof(adf));
        _images[drive] = adf; _extended[drive] = null; _weakMasks[drive] = null;
        _writeProtected[drive] = writeProtected; _dirty[drive] = dirty && !writeProtected; _changed[drive] = true;
        _mediumId[drive]++;
        InvalidateTrack(drive);
    }

    /// <summary>Inserts an extended UAE ADF image (<c>UAE--ADF</c> or <c>UAE-1ADF</c>).</summary>
    public void InsertExtendedAdf(int drive, byte[] data, bool writeProtected = true)
    {
        CheckDrive(drive);
        ArgumentNullException.ThrowIfNull(data);
        AmigaExtendedDisk disk = AmigaExtendedDisk.Parse(data);
        if (disk.MaxTrackBytes > _track.Length) _track = new byte[disk.MaxTrackBytes];
        _images[drive] = null; _extended[drive] = disk; _weakMasks[drive] = null;
        _writeProtected[drive] = writeProtected; _dirty[drive] = false; _changed[drive] = true;
        _mediumId[drive]++;
        InvalidateTrack(drive);
    }

    /// <summary>Auto-detects and inserts a standard ADF, extended UAE ADF, or DMS disk image.</summary>
    public void InsertImage(int drive, byte[] data, bool writeProtected, bool dirty = false)
    {
        CheckDrive(drive);
        ArgumentNullException.ThrowIfNull(data);
        if (AmigaDmsDecoder.IsDms(data))
            Insert(drive, AmigaDmsDecoder.DecodeToAdf(data), writeProtected, dirty);
        else if (AmigaScpDecoder.IsScp(data))
            InsertExtendedAdf(drive, AmigaScpDecoder.DecodeToExtendedAdf(data), writeProtected: true);
        else if (AmigaExtendedDisk.IsExtendedAdf(data))
            InsertExtendedAdf(drive, data, writeProtected);
        else if (data.Length == ImageBytes)
            Insert(drive, data, writeProtected, dirty);
        else
            throw new ArgumentException("Unsupported Amiga disk image format or size.", nameof(data));
    }

    /// <summary>Sets or clears a weak/fuzzy-bit MFM mask for a specific track (0..159) of a drive.</summary>
    public void SetTrackWeakBits(int drive, int track, byte[]? weakMask)
    {
        CheckDrive(drive);
        if ((uint)track >= Tracks) throw new ArgumentOutOfRangeException(nameof(track));
        if (weakMask is null)
        {
            if (_weakMasks[drive] is { } masks) masks[track] = null;
        }
        else
        {
            _weakMasks[drive] ??= new byte[Tracks][];
            _weakMasks[drive]![track] = (byte[])weakMask.Clone();
        }
        if (_cachedDrive == drive && _cachedTrack == track)
            _activeWeakMask = _weakMasks[drive]?[track];
    }

    public void Eject(int drive)
    {
        CheckDrive(drive);
        _images[drive] = null; _extended[drive] = null; _weakMasks[drive] = null; _activeWeakMask = null;
        _writeProtected[drive] = false; _dirty[drive] = false; _changed[drive] = true;
        _mediumId[drive]++;
        InvalidateTrack(drive);
    }

    /// <summary>The CIA-B port B pin levels (1 = high): /MTR, /SEL3-0, /SIDE, DIR, /STEP.</summary>
    public void SetDriveControl(byte pins)
    {
        byte previous = _control;
        _control = pins;
        int selected = SelectedDrive(pins);
        for (int drive = 0; drive < DriveCount; drive++)
        {
            if (!IsConnected(drive)) { _motor[drive] = false; continue; }
            // The motor state is latched from /MTR when the drive's /SEL falls; changes of /MTR while selected do nothing.
            if ((previous & SelectBit(drive)) != 0 && (pins & SelectBit(drive)) == 0) _motor[drive] = (pins & Motor) == 0;
        }
        if (selected >= 0 && !IsConnected(selected)) selected = -1;
        if (selected >= 0 && (previous & Step) == 0 && (pins & Step) != 0) StepHead(selected, (pins & Direction) == 0);
        _selected = selected;
        _spinning = selected >= 0 && _motor[selected];
        EnsureTrack();
        RecomputePins();
    }

    /// <summary>Reads DSKBYTR: byte ready (cleared by the read), DMA on, write, word equal and the last byte.</summary>
    // ponytail: DSKBYTR shows one byte per word (the low byte of the last word), not the bytes as they shift in.
    public ushort ReadByteRegister(ushort dmacon)
    {
        bool dmaOn = _armed && (dmacon & 0x0210) == 0x0210;
        ushort value = (ushort)((_byteReady ? 0x8000 : 0) | (dmaOn ? 0x4000 : 0) | (dmaOn && _writing ? 0x2000 : 0)
            | (_wordEqual ? 0x1000 : 0) | (_lastWord & 0xFF));
        _byteReady = false;
        return value;
    }

    /// <summary>Handles DSKPTH, DSKPTL, DSKLEN and DSKSYNC; false for any other offset.</summary>
    public bool WriteRegister(ushort offset, ushort value)
    {
        switch (offset)
        {
            case 0x020: _pointer = (_pointer & 0xFFFF) | ((uint)value << 16); return true;
            case 0x022: _pointer = (_pointer & 0xFFFF0000) | value; return true;
            case 0x024: WriteLength(value); return true;
            case 0x07E: _sync = value; return true;
            default: return false;
        }
    }

    /// <summary>
    /// Advances the rotation by one scanline (two words) while a drive with its motor on is selected. Returns the events
    /// for the bus to raise.
    /// </summary>
    // ponytail: a write only moves while a drive spins; with none spinning it stays pending and never completes until one does.
    // perf-reviewed 2026-12-08: returns at once while no spinning drive is selected (one field read per line); clock frames with the drive off 7.01 -> 7.11 ms (best of 5, 100 frames; runs of 7.1-8.0 ms, the spread of the machine); spinning with a 16383 word read DMA 7.0 -> 9.1 ms per 100 frames; 0 B.
    public int ScanlineTick(ushort dmacon, ushort adkcon)
    {
        if (!_spinning) return 0;
        bool dmaEnabled = (dmacon & 0x0210) == 0x0210, wordSync = (adkcon & 0x0400) != 0;
        return StepWord(dmaEnabled, wordSync) | StepWord(dmaEnabled, wordSync);
    }

    /// <summary>Resets the DMA and sync registers. The drive mechanics (heads, motors, media) are not touched.</summary>
    public void Reset()
    {
        _lengthWrites = 0; _pointer = 0; _length = 0;
        _armed = _writing = _awaitingSync = _byteReady = _wordEqual = false;
        _wroteSincePoll[0] = _wroteSincePoll[1] = _wroteSincePoll[2] = _wroteSincePoll[3] = false;
        DropWrite();
        _sync = 0; _lastWord = 0;
        RecomputePins();
    }

    public AmigaFloppySnapshot Capture()
    {
        // The buffer is saved only for a write that has started and is still bound to the track it was taken from.
        // A medium swapped in since the write began (its id changed) means the buffer is not the write's track any more.
        bool bound = _writeStarted && _writeDrive >= 0 && _mediumId[_writeDrive] == _writeMediumId
            && _cachedDrive == _writeDrive && _cachedTrack == _writeTrack;
        return new(_control, _motor[0], _motor[1], _cylinder[0], _cylinder[1], _changed[0], _changed[1],
            _position, _pointer, _length, _armed, _writing, _awaitingSync, _lengthWrites, _sync, _lastWord, _byteReady, _wordEqual,
            _writeStarted, _writeStart, bound ? _writeDrive : -1, bound ? _writeTrack : 0, bound ? _writeHash : 0UL,
            bound ? _track.AsSpan(0, _trackWords * 2).ToArray() : null, _weakPrng,
            _motor[2], _motor[3], _cylinder[2], _cylinder[3], _changed[2], _changed[3]);
    }

    /// <summary>Restores the drive mechanics and DMA; media are not part of the state and stay as inserted.</summary>
    public void Restore(AmigaFloppySnapshot s)
    {
        ArgumentNullException.ThrowIfNull(s);
        int selected = SelectedDrive(s.Control);
        int maxWords = AmigaMfm.TrackWords;
        for (int drive = 0; drive < DriveCount; drive++)
        {
            if (_extended[drive] is { } ext)
                maxWords = Math.Max(maxWords, ext.MaxTrackBytes / 2);
        }
        if ((uint)s.Position >= (uint)maxWords || (s.WriteStarted && (uint)s.WriteStart >= (uint)maxWords)
            || (uint)s.CylinderDf0 > MaxCylinder || (uint)s.CylinderDf1 > MaxCylinder || (uint)s.CylinderDf2 > MaxCylinder || (uint)s.CylinderDf3 > MaxCylinder
            || (uint)s.WriteTrack >= Tracks || s.WriteDrive < -1 || s.WriteDrive >= DriveCount
            || (s.Track is not null && (s.Track.Length != AmigaMfm.TrackBytes || s.WriteDrive < 0))
            || (s.Armed && (s.Length == 0 || s.Length > 0x3FFF)))
            throw new ArgumentException("Invalid Amiga floppy snapshot.", nameof(s));
        _control = s.Control;
        _motor[0] = s.MotorDf0; _motor[1] = s.MotorDf1; _motor[2] = s.MotorDf2; _motor[3] = s.MotorDf3;
        _cylinder[0] = s.CylinderDf0; _cylinder[1] = s.CylinderDf1; _cylinder[2] = s.CylinderDf2; _cylinder[3] = s.CylinderDf3;
        _changed[0] = s.ChangedDf0; _changed[1] = s.ChangedDf1; _changed[2] = s.ChangedDf2; _changed[3] = s.ChangedDf3;
        _position = s.Position; _pointer = s.DmaAddress; _length = s.Length;
        _armed = s.Armed; _writing = s.Writing; _awaitingSync = s.AwaitingSync; _lengthWrites = s.LengthWrites; _sync = s.Sync;
        _lastWord = s.LastWord; _byteReady = s.ByteReady; _wordEqual = s.WordEqual;
        _weakPrng = s.WeakPrng == 0 ? 0x9E3779B9u : s.WeakPrng;
        if (selected >= 0 && !IsConnected(selected)) selected = -1;
        _selected = selected; _spinning = _selected >= 0 && _motor[_selected];

        _writeStarted = s.WriteStarted; _writeStart = s.WriteStart; _writeTrack = s.WriteTrack;
        _writeDrive = -1; _writeMediumId = -1; _writeHash = 0;
        _cachedDrive = -1;
        // The buffer goes with the write only if the same track is in the drive now. Otherwise the write stays unbound:
        // it still runs and raises DSKBLK, but nothing is committed to any image.
        if (s.Track is not null && _images[s.WriteDrive] is { } medium && HashTrack(medium, s.WriteTrack) == s.WriteHash)
        {
            s.Track.CopyTo(_track, 0);
            _trackWords = AmigaMfm.TrackWords;
            _activeWeakMask = _weakMasks[s.WriteDrive]?[s.WriteTrack];
            _cachedDrive = s.WriteDrive; _cachedTrack = s.WriteTrack;
            _writeDrive = s.WriteDrive; _writeMediumId = _mediumId[s.WriteDrive]; _writeHash = s.WriteHash;
        }
        if (_cachedDrive < 0) EnsureTrack();
        RecomputePins();
    }

    private bool IsConnected(int drive) => drive >= 0 && drive < Math.Clamp(ConnectedDrives, 1, DriveCount);

    private static int CheckDrive(int drive) => (uint)drive < DriveCount ? drive : throw new ArgumentOutOfRangeException(nameof(drive), "Only DF0 through DF3 are fitted.");

    private static byte SelectBit(int drive) => (byte)(SelectDf0 << drive);

    // ponytail: when multiple /SEL lines are low the lowest drive is the selected one; the real combination is not defined here.
    private static int SelectedDrive(byte pins)
    {
        int selected = -1;
        for (int drive = DriveCount - 1; drive >= 0; drive--) if ((pins & SelectBit(drive)) == 0) selected = drive;
        return selected;
    }

    private int TrackOf(int drive) => _cylinder[drive] * 2 + ((_control & Side) == 0 ? 1 : 0);

    private void StepHead(int drive, bool towardHigher)
    {
        if (HasDisk(drive)) _changed[drive] = false;
        if (towardHigher) { if (_cylinder[drive] < MaxCylinder) _cylinder[drive]++; }
        else if (_cylinder[drive] > 0) _cylinder[drive]--;
    }

    // Only the drive whose medium changed loses its cached track; the other drive's buffer (and a write in it) stays.
    private void InvalidateTrack(int drive)
    {
        if (_cachedDrive == drive) _cachedDrive = -1;
        EnsureTrack();
        RecomputePins();
    }

    // The buffer holds the MFM of the selected drive's current track; a change of drive, cylinder or side re-encodes it.
    private void EnsureTrack()
    {
        if (_selected < 0) return;
        int track = TrackOf(_selected);
        if (_cachedDrive == _selected && _cachedTrack == track) return;
        Rebuild(_selected, track);
    }

    // Encodes a track of a drive's medium into the buffer (zeros with no medium) and keys the buffer to it.
    private void Rebuild(int drive, int track)
    {
        _cachedDrive = drive; _cachedTrack = track;
        _activeWeakMask = _weakMasks[drive]?[track];
        if (_images[drive] is { } image)
        {
            _trackWords = AmigaMfm.TrackWords;
            AmigaMfm.EncodeTrack(image, track / 2, track % 2, _track);
        }
        else if (_extended[drive] is { } extended)
        {
            _trackWords = extended.TrackWords(track);
            extended.EncodeTrack(track, _track);
        }
        else
        {
            _trackWords = AmigaMfm.TrackWords;
            Array.Clear(_track);
        }
        if (_position >= _trackWords) _position = 0;
    }

    // FNV-1a over the sector bytes of one track in the ADF.
    private static ulong HashTrack(byte[] image, int track)
    {
        ulong hash = 14695981039346656037UL;
        int start = track * AmigaMfm.SectorsPerTrack * AmigaMfm.SectorBytes, end = start + AmigaMfm.SectorsPerTrack * AmigaMfm.SectorBytes;
        for (int i = start; i < end; i++) hash = (hash ^ image[i]) * 1099511628211UL;
        return hash;
    }

    private void RecomputePins()
    {
        byte pins = 0xFF;
        if (_selected >= 0 && IsConnected(_selected))
        {
            int drive = _selected;
            // The motor-off RDY is pulled low by external drives (DF1-DF3) only; the internal one leaves it high.
            if (_motor[drive] || drive >= 1) pins = (byte)(pins & ~Ready);
            if (_cylinder[drive] == 0) pins = (byte)(pins & ~Track0);
            if (HasDisk(drive) && _writeProtected[drive]) pins = (byte)(pins & ~WriteProtect);
            if (_changed[drive]) pins = (byte)(pins & ~Changed);
        }
        if (pins == _pins) return;
        _pins = pins;
        PinsChanged?.Invoke();
    }

    // DSKLEN with DMAEN clear stops the disk DMA: nothing is armed and the double-write count starts again.
    private void WriteLength(ushort value)
    {
        if ((value & 0x8000) == 0) { Abort(); return; }
        if (++_lengthWrites < 2) return; // DSKLEN has to be written twice
        _lengthWrites = 0;
        DropWrite(); // arming starts a new transfer: whatever the last one left behind is gone
        _writing = (value & 0x4000) != 0;
        _length = (ushort)(value & 0x3FFF);
        _armed = _length != 0;
        _awaitingSync = true;
    }

    private void Abort()
    {
        _lengthWrites = 0;
        _armed = false;
        _writing = false;
        DropWrite();
    }

    // Forgets a write in progress; the buffer goes back to what the image holds.
    private void DropWrite()
    {
        if (_writeStarted) _cachedDrive = -1;
        _writeStarted = false; _writeDrive = -1; _writeMediumId = -1; _writeHash = 0;
        EnsureTrack();
    }

    // One word passes the head. Returns the events it caused.
    private int StepWord(bool dmaEnabled, bool wordSync)
    {
        int events = 0;
        bool dma = _armed && dmaEnabled;
        if (dma && _writing)
        {
            if (!_writeStarted) BeginWrite();
            _wroteSincePoll[_selected] = true;
            WriteTrackWord(_position, ReadChipWord(_pointer));
            _pointer += 2;
            if (--_length == 0) events |= Finish();
        }
        else
        {
            ushort word = ReadTrackWord(_position);
            _lastWord = word; _byteReady = true; _wordEqual = word == _sync;
            if (word == _sync) events |= SyncFlag; // the comparator runs whether or not WORDSYNC is set
            if (dma)
            {
                if (wordSync && _awaitingSync) { if (word == _sync) _awaitingSync = false; } // WORDSYNC only gates the start; the sync word is not transferred
                else
                {
                    WriteChipWord(_pointer, word);
                    _pointer += 2;
                    if (--_length == 0) events |= Finish();
                }
            }
        }
        if (++_position >= _trackWords)
        {
            _position = 0;
            if (HasDisk(_selected)) events |= IndexFlag; // no disk, no index
        }
        return events;
    }

    private void BeginWrite()
    {
        _writeStarted = true; _writeStart = _position;
        _writeDrive = _selected; _writeMediumId = _mediumId[_selected];
        _writeTrack = _cachedTrack;
        _writeHash = _images[_selected] is { } image ? HashTrack(image, _writeTrack) : 0;
    }

    private int Finish()
    {
        bool wasWriting = _writing;
        _armed = false; _writing = false;
        if (wasWriting) CommitTrack();
        return BlockFlag;
    }

    // The written track goes back into the image only when the same medium is still in the drive it was written to,
    // and the disk is not protected. The buffer is then encoded from the image again.
    private void CommitTrack()
    {
        int drive = _cachedDrive;
        if (_writeStarted && drive >= 0 && drive == _writeDrive && _images[drive] is { } image
            && _mediumId[drive] == _writeMediumId && !_writeProtected[drive])
        {
            if (AmigaMfm.DecodeTrack(_track, image, _cachedTrack, _writeStart, out bool changed) > 0 && changed) _dirty[drive] = true;
        }
        DropWrite();
    }

    private ushort ReadTrackWord(int word)
    {
        int offset = word * 2;
        ushort value = (ushort)((_track[offset] << 8) | _track[offset + 1]);
        byte[]? weak = _activeWeakMask;
        if (weak is not null && offset < weak.Length)
        {
            int hi = weak[offset];
            int lo = offset + 1 < weak.Length ? weak[offset + 1] : 0;
            ushort mask = (ushort)((hi << 8) | lo);
            if (mask != 0) value ^= (ushort)(NextWeakRandom() & mask);
        }
        return value;
    }

    private uint NextWeakRandom()
    {
        uint x = _weakPrng;
        x ^= x << 13;
        x ^= x >> 17;
        x ^= x << 5;
        _weakPrng = x;
        return x;
    }

    private void WriteTrackWord(int word, ushort value)
    {
        _track[word * 2] = (byte)(value >> 8);
        _track[word * 2 + 1] = (byte)value;
    }

    private ushort ReadChipWord(uint address)
    {
        int i = (int)(address & _evenChipMask);
        return (ushort)((_chipRam[i] << 8) | _chipRam[i + 1]);
    }

    private void WriteChipWord(uint address, ushort value)
    {
        int i = (int)(address & _evenChipMask);
        _chipRam[i] = (byte)(value >> 8);
        _chipRam[i + 1] = (byte)value;
    }
}
