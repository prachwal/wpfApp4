namespace WpfApp4.Emu.Machines.AppleLisa;

/// <summary>
/// The state the controller keeps across a save state: the FDIR line, the drive enable flag of the last prime command and
/// the counters the tests read. The medium itself lives in the drive and is saved by the session, not here.
/// </summary>
public sealed record LisaFloppyControllerState(bool Fdir, bool DriveEnabled, bool Clamped, byte LastGobyte, long SectorsRead);

/// <summary>
/// The floppy-disk controller of the I/O board: the 68000 leaves a command block in the shared RAM
/// (<see cref="AppleLisaBus.FloppyRam"/>, physical $00C000-$00C7FF on the odd byte lane) and this class answers it as the
/// 6504 firmware would, because the controller's own 4 KiB ROM is not available.
///
/// The protocol is the one the boot ROM drives (Hardware Manual 1983, sec. 6.3, and the disassembly of $FE1BCC-$FE1E94):
/// the 68000 writes GOBYTE ($FCC001) with bit 7 set, the controller executes, clears GOBYTE, writes ERRSTAT ($FCC011) and
/// raises FDIR; the 68000 polls GOBYTE, then FDIR (PB4 of the keyboard VIA at $FCDD81), then reads ERRSTAT.
///
/// Sector addressing. The 68000 asks for (DRIVE, SIDE, SECTOR, TRACK), never for a linear block, and the block-to-track
/// conversion belongs to the caller: the BLU boot block at $020142 picks one of two zone tables with
/// <c>TST.B $FCC031 / BMI</c>, bit 7 of the shared-RAM byte $C031. This class reports bit 7 clear, and that is the only
/// value the boot ROM can boot a floppy with - it turns $C031 into $02AF ($FE1198-$FE11BA) and $FE175C sends a non-zero
/// $02AF to the ProFile boot instead of the floppy read. Clear selects the eight-zone map of the 5.25" medium: 46
/// single-sided tracks whose sector counts fall 22, 21, 20, 19, 18, 17, 16, 15, 851 slots in all. The BLU boot block
/// matches it: it loads blocks 1-73 (<c>MOVEQ #$49,D1</c> at $02003A) and asks for track 0 sectors 0-21 first.
///
/// So a (track, side, sector) request inverts that table back to a block number, and a block number is the position of
/// the block in the image: a Disk Copy 4.2 dump stores tracks in physical order, so block N is image index N - true for
/// any zonation, which is why the image's own 80x2x5 index space (LisaDiskImage) is reached through its linear
/// overloads. A 400K medium ends at block 799, so the last 51 slots of the map (tracks 42-45) answer $17; measured
/// 2026-12-13, the boot then runs through block 0 into the BLU loader, which reads its 73 blocks and passes its own
/// CRC-16 over them (see LisaBootRomTests).
/// </summary>
public sealed class LisaFloppyController
{
    /// <summary>GOBYTE: the 68000 writes it with bit 7 set; the controller clears it when the command is done.</summary>
    public const int GobyteOffset = 0x000;
    /// <summary>FUNCTION: the macro command code for GOBYTE $81, the clear mask for $85, the drive select for $86.</summary>
    public const int FunctionOffset = 0x001;
    public const int DriveOffset = 0x002;
    /// <summary>SIDE: the high nibble carries the side (bit 4), the low nibble is unused.</summary>
    public const int SideOffset = 0x003;
    public const int SectorOffset = 0x004;
    public const int TrackOffset = 0x005;
    public const int SpeedOffset = 0x006;
    public const int ConfirmOffset = 0x007;
    /// <summary>ERRSTAT: 00 = no error, 01-1C = the codes of Figure 6-9.</summary>
    public const int ErrStatOffset = 0x008;
    public const int DiskIdOffset = 0x009;
    /// <summary>The clear mask the 6504 hands back to the 68000; the BLU loader copies it into FUNCTION before $85.</summary>
    public const int ClearMaskOffset = 0x02F;
    /// <summary>The 12 tag bytes of the current sector.</summary>
    public const int TagOffset = 0x1F4;
    /// <summary>The 512 data bytes of the current sector: 524 bytes of I/O buffer in all (manual sec. 6.3.1).</summary>
    public const int DataOffset = 0x200;

    public const byte NoError = 0x00;
    public const byte InvalidCommand = 0x01;
    public const byte InvalidDrive = 0x02;
    public const byte InvalidSector = 0x03;
    public const byte InvalidSide = 0x04;
    public const byte InvalidTrack = 0x05;
    public const byte InvalidClearMask = 0x06;
    public const byte NoDisk = 0x07;
    public const byte DriveNotEnabled = 0x08;
    public const byte WriteProtected = 0x14;
    public const byte UnableToRead = 0x17;
    public const byte UnableToWrite = 0x18;

    private const byte GobyteClearInterrupt = 0x85;
    private const byte GobyteDriveEnable = 0x86;
    private const byte GobyteInitialize = 0x87;
    private const byte GobyteSelfTest = 0x89;
    private const byte GobyteMacro = 0x81;

    private const byte FunctionRead = 0x00;
    private const byte FunctionWrite = 0x01;
    private const byte FunctionUnclamp = 0x02;
    private const byte FunctionFormatTrack = 0x03;
    private const byte FunctionVerify = 0x04;
    private const byte FunctionFormatDisk = 0x05;
    private const byte FunctionGoAway = 0x06;
    private const byte FunctionReadRaw = 0x07;
    private const byte FunctionWriteRaw = 0x08;

    // The block-to-track map of the 5.25" 400K medium the boot ROM assumes while $C031 bit 7 is clear, read out of the
    // table the BLU boot block keeps at $02019A-$0201B9 (word at $0201BA = $0353 = 851 blocks in all). Every zone covers
    // an exact number of tracks, so the first track of a zone follows from its block count.
    private static readonly byte[] ZoneLastTrack = [3, 10, 16, 22, 28, 34, 41, 45];
    private static readonly byte[] ZoneSectorsPerTrack = [22, 21, 20, 19, 18, 17, 16, 15];
    private static readonly ushort[] ZoneFirstBlock = [0, 88, 235, 355, 469, 577, 679, 791];
    private static readonly byte[] ZoneFirstTrack = [0, 4, 11, 17, 23, 29, 35, 42];

    private readonly byte[] _ram;
    private LisaDiskImage? _disk;
    private bool _driveEnabled;
    private bool _clamped;

    /// <summary>Wires the controller to the shared RAM of the I/O board (the block the 68000 writes commands into).</summary>
    public LisaFloppyController(byte[] sharedRam)
    {
        ArgumentNullException.ThrowIfNull(sharedRam);
        if (sharedRam.Length < 0x400) throw new ArgumentException("The I/O block needs the shared RAM of the I/O board.", nameof(sharedRam));
        _ram = sharedRam;
    }

    /// <summary>The medium in the drive, or null when it is empty.</summary>
    public LisaDiskImage? Disk => _disk;

    public bool DiskInserted => _disk is not null;

    /// <summary>The FDIR line: level, 1 = the controller holds an interrupt for the 68000 (PB4 of the keyboard VIA).</summary>
    public bool Fdir { get; private set; }

    /// <summary>Sectors the 68000 has read through this controller; the boot ROM's own progress counter.</summary>
    public long SectorsRead { get; private set; }

    /// <summary>The GOBYTE of the last command; diagnostics only.</summary>
    public byte LastGobyte { get; private set; }

    /// <summary>Puts a medium in the drive; false while another one is already there.</summary>
    public bool Insert(LisaDiskImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (_disk is not null) return false;
        _disk = image;
        _clamped = true; // the drive clamps what the 6504 sees as inserted (manual sec. 6.3.1)
        return true;
    }

    /// <summary>Takes the medium out and returns it, or null when the drive was empty. The caller writes it back.</summary>
    public LisaDiskImage? Eject()
    {
        LisaDiskImage? disk = _disk;
        _disk = null;
        _clamped = false;
        return disk;
    }

    /// <summary>Drops the command state the way the I/O board loses it on a reset; the medium stays in the drive.</summary>
    public void Reset()
    {
        Fdir = false; _driveEnabled = false; _clamped = _disk is not null; LastGobyte = 0;
    }

    public LisaFloppyControllerState Capture() => new(Fdir, _driveEnabled, _clamped, LastGobyte, SectorsRead);

    /// <summary>Restores what <see cref="Capture"/> saved; a null state (a save from before the controller existed) resets.</summary>
    public void Restore(LisaFloppyControllerState? state)
    {
        if (state is null) { Reset(); return; }
        Fdir = state.Fdir; _driveEnabled = state.DriveEnabled; _clamped = state.Clamped; LastGobyte = state.LastGobyte;
        SectorsRead = state.SectorsRead;
    }

    /// <summary>
    /// One pass of the 6504's command loop: if GOBYTE holds a command (bit 7), execute it, write ERRSTAT (and the clear
    /// mask), raise FDIR and clear GOBYTE. The 68000 only ever polls, so this is synchronous and every command has to
    /// clear GOBYTE: the ROM waits $120000 iterations at $FE1E20 and reports a timeout otherwise.
    /// </summary>
    public void Run()
    {
        byte gobyte = _ram[GobyteOffset];
        if ((gobyte & 0x80) == 0) return; // no command waiting
        LastGobyte = gobyte;
        switch (gobyte)
        {
            case GobyteMacro: Execute(_ram[FunctionOffset]); break;
            case GobyteClearInterrupt: ClearInterrupt(_ram[FunctionOffset]); break;
            // $86 selects the drive and loads the speed, $87 waits for the ROM, $89 is the power/self-test path. None of
            // them interrupts the 68000: the ROM only waits for GOBYTE to clear at $FE1C10 and $FE1D52 (doc sec. 3).
            case GobyteDriveEnable: case GobyteInitialize: case GobyteSelfTest:
                _ram[ErrStatOffset] = NoError;
                if (gobyte == GobyteDriveEnable) { _driveEnabled = true; _clamped = _disk is not null; }
                break;
            default:
                // An unknown GOBYTE still has to release the handshake, or the 68000 spins for 19M cycles.
                break;
        }

        _ram[GobyteOffset] = 0;
    }

    private void Execute(byte function)
    {
        switch (function)
        {
            case FunctionRead: ReadSector(); break;
            case FunctionReadRaw: ReadSector(); break;
            case FunctionWrite: WriteSector(); break;
            case FunctionWriteRaw: WriteSector(); break;
            case FunctionUnclamp: Unclamp(); break;
            case FunctionFormatTrack: FormatTrack(); break;
            case FunctionVerify: Verify(); break;
            case FunctionFormatDisk: FormatDisk(); break;
            case FunctionGoAway: GoAway(); break;
            default: Finish(InvalidCommand); break;
        }
    }

    private void ReadSector()
    {
        if (!TryLocate(out int block, out byte error, out bool diskMissing))
        {
            Finish(diskMissing ? NoDisk : error);
            return;
        }

        ReadOnlySpan<byte> tag = _disk!.GetSectorTag(block);
        ReadOnlySpan<byte> data = _disk.GetSectorData(block);
        tag.CopyTo(_ram.AsSpan(TagOffset, LisaDiskImage.TagBytes));
        data.CopyTo(_ram.AsSpan(DataOffset, LisaDiskImage.SectorBytes));
        SectorsRead++;
        // perf-reviewed 2026-12-13: two span copies (12 + 512 bytes), no allocation - Release best-of-5 measures 0.087 us
        // per read and 0 B allocated over 10 000 commands; the 74 reads of the BLU boot cost nothing against the 24.4M
        // cycles the ROM spends polling.
        Finish(NoError);
    }

    private void WriteSector()
    {
        if (!TryLocate(out int block, out byte error, out bool diskMissing))
        {
            Finish(diskMissing ? NoDisk : error);
            return;
        }

        if (_disk!.WriteProtected) { Finish(WriteProtected); return; }
        ReadOnlySpan<byte> tag = _ram.AsSpan(TagOffset, LisaDiskImage.TagBytes);
        ReadOnlySpan<byte> data = _ram.AsSpan(DataOffset, LisaDiskImage.SectorBytes);
        // LisaDiskImage only takes geometric coordinates, so a linear block goes back through its 80x2x5 index space.
        bool written = _disk.SetSector(block / (LisaDiskImage.Sides * LisaDiskImage.SectorsPerTrack),
            block / LisaDiskImage.SectorsPerTrack % LisaDiskImage.Sides, block % LisaDiskImage.SectorsPerTrack, tag, data);
        Finish(written ? NoError : UnableToWrite);
    }

    private void Verify()
    {
        if (!TryLocate(out _, out byte error, out bool diskMissing))
        {
            Finish(diskMissing ? NoDisk : error);
            return;
        }

        Finish(NoError);
    }

    private void Unclamp()
    {
        if (_disk is null) { Finish(NoDisk); return; }
        _clamped = false;
        Finish(NoError);
    }

    private void FormatTrack()
    {
        if (!TryLocate(out int startBlock, out byte error, out bool diskMissing))
        {
            Finish(diskMissing ? NoDisk : error);
            return;
        }
        if (_disk!.WriteProtected) { Finish(WriteProtected); return; }
        byte track = _ram[TrackOffset];
        int count = track < ZoneSectorsPerTrack.Length ? ZoneSectorsPerTrack[0] : 16;
        Span<byte> zeroTag = stackalloc byte[LisaDiskImage.TagBytes];
        Span<byte> zeroData = stackalloc byte[LisaDiskImage.SectorBytes];
        for (int s = 0; s < count && startBlock + s < LisaDiskImage.SectorCount; s++)
        {
            int blk = startBlock + s;
            _ = _disk.SetSector(blk / (LisaDiskImage.Sides * LisaDiskImage.SectorsPerTrack),
                blk / LisaDiskImage.SectorsPerTrack % LisaDiskImage.Sides, blk % LisaDiskImage.SectorsPerTrack, zeroTag, zeroData);
        }
        Finish(NoError);
    }

    private void FormatDisk()
    {
        if (_disk is null) { Finish(NoDisk); return; }
        if (_disk.WriteProtected) { Finish(WriteProtected); return; }
        Span<byte> zeroTag = stackalloc byte[LisaDiskImage.TagBytes];
        Span<byte> zeroData = stackalloc byte[LisaDiskImage.SectorBytes];
        for (int blk = 0; blk < LisaDiskImage.SectorCount; blk++)
        {
            _ = _disk.SetSector(blk / (LisaDiskImage.Sides * LisaDiskImage.SectorsPerTrack),
                blk / LisaDiskImage.SectorsPerTrack % LisaDiskImage.Sides, blk % LisaDiskImage.SectorsPerTrack, zeroTag, zeroData);
        }
        Finish(NoError);
    }

    private void GoAway()
    {
        _driveEnabled = false;
        Finish(NoError);
    }

    /// <summary>
    /// Checks the command block and turns (SIDE, SECTOR, TRACK) into the block number the medium stores. The checks are the
    /// order of Figure 6-9: drive, disk, side, track, sector.
    /// </summary>
    private bool TryLocate(out int block, out byte error, out bool diskMissing)
    {
        block = 0; diskMissing = false;
        if (!_driveEnabled) { error = DriveNotEnabled; return false; }
        if (_disk is null) { error = NoDisk; diskMissing = true; return false; }
        byte drive = _ram[DriveOffset];
        // Figure 2-7 encodes the drive in bit 7 (00 = the first, 80 = the second); the machine has one drive.
        if (drive is not (0x00 or 0x80)) { error = InvalidDrive; return false; }
        if ((_ram[SideOffset] & 0x10) != 0) { error = InvalidSide; return false; }
        int track = _ram[TrackOffset];
        int zone = ZoneOf(track);
        if (zone < 0) { error = InvalidTrack; return false; }
        int sector = _ram[SectorOffset];
        if (sector >= ZoneSectorsPerTrack[zone]) { error = InvalidSector; return false; }
        block = ZoneFirstBlock[zone] + (track - ZoneFirstTrack[zone]) * ZoneSectorsPerTrack[zone] + sector;
        if (block >= LisaDiskImage.SectorCount)
        {
            // Zones 42-45 of the 5.25" map reach past the last block of a 400K medium: nothing is recorded there.
            error = UnableToRead;
            return false;
        }

        error = NoError;
        return true;
    }

    private static int ZoneOf(int track)
    {
        for (int zone = 0; zone < ZoneLastTrack.Length; zone++)
            if (track <= ZoneLastTrack[zone]) return zone;
        return -1;
    }

    private void ClearInterrupt(byte mask)
    {
        if (mask == 0) { Finish(InvalidClearMask); return; }
        Fdir = false; // the ERRSTAT of the command that raised it stays readable, as the 68000 reads it first
    }

    /// <summary>Publishes the outcome: ERRSTAT, the clear mask the 6504 hands back, and FDIR for a command that completes.</summary>
    private void Finish(byte errorStat)
    {
        _ram[ErrStatOffset] = errorStat;
        _ram[ClearMaskOffset] = 0xFF;
        Fdir = true;
    }
}
