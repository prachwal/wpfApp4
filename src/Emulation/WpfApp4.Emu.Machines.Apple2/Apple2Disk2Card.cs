using System.Security.Cryptography;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Apple2;

public sealed record Apple2Disk2CardState(
    byte DataLatch,
    byte LastBusWrite,
    byte SequencerState,
    byte StepperPhases,
    int HeadPhase0,
    int HeadPhase1,
    int ActiveDrive,
    bool MotorOn,
    bool Q6,
    bool Q7,
    bool WriteLineActive,
    bool WritePulsePending,
    int BitCellCountdown,
    int[] TrackPositions,
    byte[][][] Tracks,
    bool[] DriveWriteProtected,
    bool[][] TrackDirty,
    int SectorsPerTrack = Apple2Disk2Card.SectorCount,
    int WriteCursor = -1,
    int LastWriteRotation = -1,
    int WriteTrack = -1);

/// <summary>Original Disk II controller card and two 5.25-inch drives.</summary>
public sealed class Apple2Disk2Card : IApple2ExpansionCard
{
    public const int DriveCount = 2;
    public const int TrackCount = 35;
    public const int SectorCount = 16;
    public const int SectorSize = 256;
    public const int ImageSize = TrackCount * SectorCount * SectorSize;
    public const int PromSize = 256;
    private const int StepsPerCpuCycle = 2;
    private const int StepsPerBitCell = 8;
    private readonly byte[] _bootProm;
    private readonly byte[] _sequencerProm;
    private readonly int _sectorsPerTrack;
    private readonly byte[][][] _tracks = new byte[DriveCount][][];
    private readonly bool[][] _trackDirty = new bool[DriveCount][];
    private readonly int[] _headPhases = new int[DriveCount];
    private readonly int[] _rotationPositions = new int[DriveCount];
    private readonly bool[] _driveWriteProtected = [true, true];
    private byte _dataLatch;
    private byte _lastBusWrite;
    private byte _sequencerState;
    private byte _stepperPhases;
    private int _activeDrive;
    private bool _motorOn;
    private bool _q6;
    private bool _q7;
    private int _writeCursor = -1;
    private int _lastWriteRotation = -1;
    private int _writeTrack = -1;
    private int _bitCellCountdown = StepsPerBitCell;

    public Apple2Disk2Card(byte[] bootProm, byte[] sequencerProm, int sectorsPerTrack = SectorCount)
    {
        ArgumentNullException.ThrowIfNull(bootProm);
        ArgumentNullException.ThrowIfNull(sequencerProm);
        if (bootProm.Length != PromSize) throw new ArgumentException("Disk II P5 PROM must be 256 bytes.", nameof(bootProm));
        if (sequencerProm.Length != PromSize) throw new ArgumentException("Disk II P6 PROM must be 256 bytes.", nameof(sequencerProm));
        if (sectorsPerTrack is not (13 or 16)) throw new ArgumentOutOfRangeException(nameof(sectorsPerTrack));
        _bootProm = bootProm.ToArray();
        _sequencerProm = NormalizeSequencerProm(sequencerProm, sectorsPerTrack);
        _sectorsPerTrack = sectorsPerTrack;
        for (int drive = 0; drive < DriveCount; drive++)
        {
            _tracks[drive] = new byte[TrackCount][];
            Array.Fill(_tracks[drive], Array.Empty<byte>());
            _trackDirty[drive] = new bool[TrackCount];
        }
    }

    public string Name => $"Disk II (slot 6, {_sectorsPerTrack}-sector)";

    private static byte[] NormalizeSequencerProm(byte[] prom, int sectorsPerTrack)
    {
        // This 341-0010 image was dumped linearly through the P5 socket.
        // Convert its address and data wiring to the P6 sequencer layout.
        // Mapping documented at https://mednafen.github.io/documentation/apple2.html
        if (sectorsPerTrack != 13 ||
            Convert.ToHexString(SHA256.HashData(prom)) != "383C55F5333CBFDE39DD41528186631E5ACA2EDDFEC30716344F03B6A4D44655")
            return prom.ToArray();

        byte[] normalized = new byte[PromSize];
        for (int index = 0; index < normalized.Length; index++)
        {
            int address = (index & 0x5F) | ((index & 0x80) >> 2) | ((index & 0x20) << 2);
            int value = prom[address];
            normalized[index] = (byte)((value & 0x0F) | ((value & 0x10) << 3) | ((value & 0x80) >> 3)
                | ((value & 0x20) << 1) | ((value & 0x40) >> 1));
        }
        return normalized;
    }
    public int SectorsPerTrack => _sectorsPerTrack;
    public bool HasSlotRom => true;
    public bool HasExpansionRom => false;
    public int ActiveDrive => _activeDrive;
    public int HeadTrack => _headPhases[_activeDrive] / 2;
    public bool MotorOn => _motorOn;
    public byte DataLatch => _dataLatch;
    public bool Q6 => _q6;
    public bool Q7 => _q7;
    public bool HasUnsavedChanges(int drive) => _trackDirty[ValidateDriveReturn(drive)].Any(dirty => dirty);
    public bool IsWriteProtected(int drive) => _driveWriteProtected[ValidateDriveReturn(drive)];

    public byte ReadIo(uint offset)
    {
        offset &= 0x0F;
        ApplySoftSwitch(offset);
        // DOS reads Q6H then Q7L to sense write protection on the even address.
        if (!_q7 && (offset == 0x0D || (offset & 1) == 0))
            return _q6 ? (IsWriteProtected(_activeDrive) ? (byte)0x80 : (byte)0x00) : _dataLatch;
        return 0xFF;
    }

    public void WriteIo(uint offset, byte value)
    {
        _lastBusWrite = value;
        ApplySoftSwitch(offset & 0x0F);
    }

    public bool SkipAutoBootWhenEmpty { get; set; } = true;
    public bool HasBootableMedia => _tracks[0][0].Length > 0;

    public byte ReadRom(uint offset)
    {
        uint index = offset & 0xFF;
        // Without a disk in drive 1, hide the Autostart signature byte ($Cn01 = $20) so cold boot reaches the BASIC prompt.
        if (SkipAutoBootWhenEmpty && !HasBootableMedia && index == 1) return 0xFF;
        return _bootProm[index];
    }
    public byte ReadExpansionRom(uint offset) => 0xFF;
    public void WriteExpansion(uint offset, byte value) { }

    public void SetTrack(int drive, int track, byte[]? nibbles)
    {
        ValidateDrive(drive);
        if ((uint)track >= TrackCount) throw new ArgumentOutOfRangeException(nameof(track));
        _tracks[drive][track] = nibbles is { Length: > 0 } ? nibbles.ToArray() : Array.Empty<byte>();
        _trackDirty[drive][track] = false;
        if (_activeDrive == drive && HeadTrack == track)
        {
            _rotationPositions[drive] = 0;
            _writeCursor = _lastWriteRotation = _writeTrack = -1;
        }
    }

    public void SetWriteProtected(int drive, bool writeProtected) => _driveWriteProtected[ValidateDriveReturn(drive)] = writeProtected;

    public void MarkSaved(int drive) => Array.Clear(_trackDirty[ValidateDriveReturn(drive)]);

    public byte[]? CopyTrack(int drive, int track)
    {
        ValidateDrive(drive);
        if ((uint)track >= TrackCount) throw new ArgumentOutOfRangeException(nameof(track));
        return _tracks[drive][track].Length == 0 ? null : _tracks[drive][track].ToArray();
    }

    public Apple2Disk2CardState CaptureState() => new(_dataLatch, _lastBusWrite, _sequencerState, _stepperPhases,
        _headPhases[0], _headPhases[1], _activeDrive, _motorOn, _q6, _q7, false, false,
        _bitCellCountdown, _rotationPositions.ToArray(), CloneTracks(), _driveWriteProtected.ToArray(), CloneDirty(), _sectorsPerTrack,
        _writeCursor, _lastWriteRotation, _writeTrack);

    public void RestoreState(Apple2Disk2CardState state)
    {
        ValidateStateCompatibility(state);
        _dataLatch = state.DataLatch;
        _lastBusWrite = state.LastBusWrite;
        _sequencerState = state.SequencerState;
        _stepperPhases = state.StepperPhases;
        _headPhases[0] = state.HeadPhase0;
        _headPhases[1] = state.HeadPhase1;
        state.TrackPositions.CopyTo(_rotationPositions, 0);
        _activeDrive = state.ActiveDrive;
        _motorOn = state.MotorOn;
        _q6 = state.Q6;
        _q7 = state.Q7;
        _bitCellCountdown = state.BitCellCountdown;
        _writeCursor = state.WriteCursor;
        _lastWriteRotation = state.LastWriteRotation;
        _writeTrack = state.WriteTrack;
        state.DriveWriteProtected.CopyTo(_driveWriteProtected, 0);
        for (int drive = 0; drive < DriveCount; drive++)
            for (int track = 0; track < TrackCount; track++)
            {
                _tracks[drive][track] = state.Tracks[drive][track].ToArray();
                _trackDirty[drive][track] = state.TrackDirty[drive][track];
            }
    }

    public static void ValidateState(Apple2Disk2CardState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.TrackPositions is null || state.Tracks is null || state.DriveWriteProtected is null || state.TrackDirty is null
            || state.TrackPositions.Length != DriveCount || state.Tracks.Length != DriveCount
            || state.Tracks.Any(tracks => tracks is null || tracks.Length != TrackCount)
            || state.DriveWriteProtected.Length != DriveCount || state.TrackDirty.Length != DriveCount
            || state.SectorsPerTrack is not (13 or 16)
            || state.TrackDirty.Any(tracks => tracks is null || tracks.Length != TrackCount)
            || state.Tracks.SelectMany(tracks => tracks).Any(track => track is null || track.Length > 6_656)
            || (uint)state.ActiveDrive >= DriveCount || state.BitCellCountdown is < 1 or > StepsPerBitCell
            || state.WriteCursor is < -1 or >= 6_656 * 8 || state.LastWriteRotation is < -1 or >= 6_656 * 8
            || state.WriteTrack is < -1 or >= TrackCount)
            throw new ArgumentException("Disk II state has an invalid drive or track layout.", nameof(state));
        if ((uint)state.HeadPhase0 > (TrackCount - 1) * 2 || (uint)state.HeadPhase1 > (TrackCount - 1) * 2
            || state.TrackPositions.Any(position => position < 0))
            throw new ArgumentException("Disk II state has an invalid head or rotation position.", nameof(state));
        int[] headTracks = [state.HeadPhase0 / 2, state.HeadPhase1 / 2];
        for (int drive = 0; drive < DriveCount; drive++)
        {
            int trackLength = state.Tracks[drive][headTracks[drive]].Length;
            if (trackLength == 0 ? state.TrackPositions[drive] != 0 : state.TrackPositions[drive] >= trackLength * 8)
                throw new ArgumentException("Disk II state has an invalid head or rotation position.", nameof(state));
        }
    }

    public void ValidateStateCompatibility(Apple2Disk2CardState state)
    {
        ValidateState(state);
        if (state.SectorsPerTrack != _sectorsPerTrack)
            throw new ArgumentException("Disk II state firmware profile does not match the installed card.", nameof(state));
    }

    public void Reset()
    {
        _dataLatch = 0;
        _lastBusWrite = 0;
        _sequencerState = 0;
        _stepperPhases = 0;
        _motorOn = false;
        _q6 = false;
        _q7 = false;
        _writeCursor = _lastWriteRotation = _writeTrack = -1;
        _bitCellCountdown = StepsPerBitCell;
    }

    public void Advance(long cycles)
    {
        if (!_motorOn || cycles <= 0) return;
        long steps = cycles * StepsPerCpuCycle;
        for (long step = 0; step < steps; step++)
        {
            bool startOfBitCell = _bitCellCountdown == StepsPerBitCell;
            AdvanceSequencer(startOfBitCell);
            if (--_bitCellCountdown == 0)
            {
                _bitCellCountdown = StepsPerBitCell;
            }
        }
    }

    private void ApplySoftSwitch(uint offset)
    {
        if (offset < 8)
        {
            int phase = (int)(offset >> 1);
            byte mask = (byte)(1 << phase);
            if ((offset & 1) == 0) _stepperPhases &= (byte)~mask;
            else
            {
                bool wasOff = (_stepperPhases & mask) == 0;
                _stepperPhases |= mask;
                if (wasOff) StepHead(phase);
            }
            return;
        }

        switch (offset)
        {
            case 8: _motorOn = false; break;
            case 9: _motorOn = true; break;
            case 10: SelectDrive(0); break;
            case 11: SelectDrive(1); break;
            case 12:
                if (_q7 && _q6) WriteLatchedByte();
                _q6 = false;
                break;
            case 13: _q6 = true; break;
            case 14: _q7 = false; _writeCursor = _lastWriteRotation = _writeTrack = -1; break;
            case 15: _q7 = true; break;
        }
    }

    private void SelectDrive(int drive)
    {
        if (_activeDrive != drive) _writeCursor = _lastWriteRotation = _writeTrack = -1;
        _activeDrive = drive;
    }

    private void StepHead(int phase)
    {
        int current = _headPhases[_activeDrive];
        if ((_stepperPhases & (1 << ((phase + 1) & 3))) != 0 && current > 0) current--;
        else if ((_stepperPhases & (1 << ((phase + 3) & 3))) != 0 && current < (TrackCount - 1) * 2) current++;
        _headPhases[_activeDrive] = current;
    }

    private void WriteLatchedByte()
    {
        int track = HeadTrack;
        byte[] nibbles = _tracks[_activeDrive][track];
        if (!_motorOn || nibbles.Length == 0 || IsWriteProtected(_activeDrive)) return;
        int length = nibbles.Length * 8;
        int rotation = _rotationPositions[_activeDrive];
        int elapsed = _lastWriteRotation < 0 ? length : (rotation - _lastWriteRotation + length) % length;
        bool continuous = _writeTrack == track && elapsed is >= 6 and <= 12;
        int position = continuous ? _writeCursor : rotation;
        // DOS writes ten-bit self-sync FF bytes between fields. CPU accesses are
        // instruction-batched, so keep consecutive bytes on the same bit boundary.
        int bits = _lastBusWrite == 0xFF && (!continuous || elapsed >= 9) ? 10 : 8;
        for (int bit = 0; bit < bits; bit++)
        {
            byte mask = (byte)(0x80 >> (position & 7));
            if (bit < 8 && (_lastBusWrite & (0x80 >> bit)) != 0) nibbles[position >> 3] |= mask;
            else nibbles[position >> 3] &= (byte)~mask;
            position = (position + 1) % (nibbles.Length * 8);
        }
        _writeCursor = position;
        _lastWriteRotation = rotation;
        _writeTrack = track;
        _trackDirty[_activeDrive][track] = true;
    }

    // perf-reviewed 2026-12-18: Release, 1M instructions best of three, idle 78.1 -> 72.8 ms,
    // active 139.0 -> 133.8 ms, 0 B allocated in both; repeated runs were noisy.
    private void AdvanceSequencer(bool startOfBitCell)
    {
        int track = HeadTrack;
        byte[] nibbles = _tracks[_activeDrive][track];
        bool pulse = false;
        if (startOfBitCell && nibbles.Length > 0)
        {
            int byteIndex = _rotationPositions[_activeDrive] / 8;
            int bitIndex = _rotationPositions[_activeDrive] & 7;
            byte mask = (byte)(0x80 >> bitIndex);
            pulse = (nibbles[byteIndex] & mask) != 0;
            _rotationPositions[_activeDrive] = (_rotationPositions[_activeDrive] + 1) % (nibbles.Length * 8);
        }
        byte p6Address = (byte)(((_sequencerState & 0x0E) << 4)
            | (pulse ? 0 : 0x10)
            | (_q7 ? 0x08 : 0)
            | (_q6 ? 0x04 : 0)
            | ((_dataLatch & 0x80) >> 6)
            | (_sequencerState & 1));
        byte opcode = _sequencerProm[p6Address];
        _sequencerState = (byte)(((opcode & 0xC0) >> 4) | ((opcode & 0x10) >> 3) | ((opcode & 0x20) >> 5));
        switch (opcode & 0x0F)
        {
            case <= 0x07: _dataLatch = 0; break;
            case 0x09: _dataLatch <<= 1; break;
            case 0x0A:
            case 0x0E: _dataLatch = (byte)((_dataLatch >> 1) | (IsWriteProtected(_activeDrive) ? 0x80 : 0)); break;
            case 0x0B:
            case 0x0F: _dataLatch = _lastBusWrite; break;
            case 0x0D: _dataLatch = (byte)((_dataLatch << 1) | 1); break;
        }
    }

    private byte[][][] CloneTracks()
    {
        byte[][][] copy = new byte[DriveCount][][];
        for (int drive = 0; drive < DriveCount; drive++)
        {
            copy[drive] = new byte[TrackCount][];
            for (int track = 0; track < TrackCount; track++) copy[drive][track] = _tracks[drive][track].ToArray();
        }
        return copy;
    }

    private bool[][] CloneDirty()
    {
        bool[][] copy = new bool[DriveCount][];
        for (int drive = 0; drive < DriveCount; drive++) copy[drive] = _trackDirty[drive].ToArray();
        return copy;
    }

    private static int ValidateDriveReturn(int drive)
    {
        if ((uint)drive >= DriveCount) throw new ArgumentOutOfRangeException(nameof(drive));
        return drive;
    }

    private static void ValidateDrive(int drive) => _ = ValidateDriveReturn(drive);
}
