using WpfApp4.Emu.Devices.Via6522;

namespace WpfApp4.Emu.Machines.Commodore;

public sealed record Cbm1541MechanicsState(Commodore1541TrackState?[] Tracks, int Side, int HeadPosition,
    int LastPhase, int CellPhase, int BytePhase, int ByteValue, int SyncOnes, int WriteBitCount, int WriteByte,
    bool ByteReadyPulse, bool LastMotorOn, bool LastWriteMode, bool WriteProtected, int SpinUpCyclesRemaining);

/// <summary>Minimal 1541 spindle, stepper, and read-head connection to VIA2.</summary>
public sealed class Cbm1541DiskMechanics
{
    public const int CyclesPerRevolution = Cbm1541DriveMachine.DriveClockHz / 5; // 300 RPM.
    public const int SpinUpApproximationCycles = Cbm1541DriveMachine.DriveClockHz * 3 / 10; // 300 ms approximation.
    private const int Track18HalfTrackSlot = 34;

    private static readonly int[] CellCyclesQuarterUnits = [16, 15, 14, 13];
    private static readonly int[] StepPhases = [0, 1, 2, 3];
    private readonly Via6522 _via;
    private IReadOnlyList<Commodore1541Track?> _tracks = Array.Empty<Commodore1541Track?>();
    private IReadOnlyList<Commodore1541Track?> _allTracks = Array.Empty<Commodore1541Track?>();
    private IReadOnlyList<Commodore1541Track?> _firstSide = Array.Empty<Commodore1541Track?>();
    private IReadOnlyList<Commodore1541Track?> _secondSide = Array.Empty<Commodore1541Track?>();
    private int _side;
    private int _lastPhase;
    private int _cellPhase;
    private int _bytePhase;
    private int _byteValue;
    private int _syncOnes;
    private int _writeBitCount;
    private int _writeByte;
    private bool _byteReadyPulse;
    private bool _lastMotorOn;
    private bool _lastWriteMode;
    private bool _writeProtected = true;
    private int _spinUpCyclesRemaining;

    internal Cbm1541DiskMechanics(Via6522 via)
    {
        _via = via;
        _via.PortBOutputChanged += OnPortBOutputChanged;
        _via.SetCa1(true);
    }

    public bool MotorOn => (_via.PortBOutput & 0x04) != 0;
    public bool IsWriteProtected => _writeProtected;
    public bool IsSpunUp => MotorOn && _spinUpCyclesRemaining == 0;
    public int SpinUpCyclesRemaining => _spinUpCyclesRemaining;
    public int HeadPosition { get; private set; }
    public int RotationBitPosition => CurrentTrack?.BitPosition ?? 0;
    public byte Density => (byte)((_via.PortBOutput >> 5) & 0x03);
    public Commodore1541Track? CurrentTrack => HeadPosition < _tracks.Count ? _tracks[HeadPosition] : null;
    public IReadOnlyList<Commodore1541Track?> Tracks => _allTracks;
    public event Action? ByteReady;

    internal Cbm1541MechanicsState CaptureState() => new([.. _allTracks.Select(t => t?.CaptureState())], _side, HeadPosition,
        _lastPhase, _cellPhase, _bytePhase, _byteValue, _syncOnes, _writeBitCount, _writeByte, _byteReadyPulse,
        _lastMotorOn, _lastWriteMode, _writeProtected, _spinUpCyclesRemaining);

    internal void RestoreState(Cbm1541MechanicsState state)
    {
        if (state.Tracks.Length is not (0 or 84 or 168) || state.Side is < 0 or > 1 || state.HeadPosition is < 0 or > 83)
            throw new InvalidDataException("Invalid disk mechanics state.");
        Commodore1541Track?[] tracks = [.. state.Tracks.Select(t => t is null ? null : Commodore1541Track.RestoreState(t))];
        _side = state.Side; SetTracks(tracks); HeadPosition = state.HeadPosition;
        (_lastPhase, _cellPhase, _bytePhase, _byteValue, _syncOnes, _writeBitCount, _writeByte) =
            (state.LastPhase, state.CellPhase, state.BytePhase, state.ByteValue, state.SyncOnes, state.WriteBitCount, state.WriteByte);
        (_byteReadyPulse, _lastMotorOn, _lastWriteMode, _writeProtected, _spinUpCyclesRemaining) =
            (state.ByteReadyPulse, state.LastMotorOn, state.LastWriteMode, state.WriteProtected, state.SpinUpCyclesRemaining);
    }

    public void LoadTracks(IReadOnlyList<Commodore1541Track?> tracks, bool writeProtected = true)
    {
        ArgumentNullException.ThrowIfNull(tracks);
        if (tracks.Count > 84) throw new ArgumentException("A 1541 disk has at most 84 half-track slots.", nameof(tracks));
        _side = 0;
        SetTracks(tracks);
        _writeProtected = writeProtected;
        ResetReadState();
        _via.SetCa1(true);
        SetWriteProtectInput();
        SetSync(false);
        _spinUpCyclesRemaining = MotorOn && CurrentTrack is not null ? SpinUpApproximationCycles : 0;
    }

    internal void LoadDoubleSidedTracks(IReadOnlyList<Commodore1541Track?> tracks, bool writeProtected)
    {
        if (tracks.Count != 168) throw new ArgumentException("Expected 168 half-tracks.", nameof(tracks));
        LoadTracks(Array.Empty<Commodore1541Track?>(), writeProtected);
        SetTracks(tracks);
        _spinUpCyclesRemaining = MotorOn && CurrentTrack is not null ? SpinUpApproximationCycles : 0;
    }

    internal void SelectSide(int side)
    {
        if (_side == side) return;
        _side = side;
        _tracks = side == 0 ? _firstSide : _secondSide;
        ResetReadState();
        _via.SetCa1(true);
        SetSync(false);
    }

    private void SetTracks(IReadOnlyList<Commodore1541Track?> tracks)
    {
        _allTracks = tracks;
        _firstSide = tracks.Count == 168 ? tracks.Take(84).ToArray() : tracks;
        _secondSide = tracks.Count == 168 ? tracks.Skip(84).ToArray() : Array.Empty<Commodore1541Track?>();
        _tracks = _side == 0 ? _firstSide : _secondSide;
    }

    internal void SeekTrack(int track)
    {
        HeadPosition = Math.Clamp(track * 2, 0, 83);
        ResetReadState();
        _via.SetCa1(true);
        SetSync(false);
    }

    // perf-reviewed 2026-12-18: active-side track list selected on side changes; Release best-of-five, 2M cycles:
    // motor off 2.09 -> 2.16 ms, motor on 34.84 -> 35.58 ms, 0 B in both versions.
    public void AdvanceCycle()
    {
        if (_byteReadyPulse)
        {
            _via.SetCa1(true);
            _byteReadyPulse = false;
        }

        if (!MotorOn) return;
        if (_spinUpCyclesRemaining > 0) _spinUpCyclesRemaining--;
        var track = CurrentTrack;
        if (track is null) return;

        _cellPhase += 4;
        var cellCycles = CellCyclesQuarterUnits[track.GetSpeedZoneAtBit(track.BitPosition)];
        if (_cellPhase < cellCycles) return;
        _cellPhase -= cellCycles;

        if (_spinUpCyclesRemaining > 0)
        {
            track.AdvanceBits(1);
            ResetFramingState();
            SetSync(false);
            _via.SetCa1(true);
            return;
        }
        var writeMode = IsWriteMode;
        if (writeMode != _lastWriteMode)
        {
            _lastWriteMode = writeMode;
            _writeBitCount = 0;
            _writeByte = 0;
            ResetFramingState();
            SetSync(false);
            _via.SetCa1(true);
        }
        if (writeMode)
        {
            WriteCell(track);
            SetSync(false);
            return;
        }
        var bit = track.ReadBit();
        var wasInSync = _syncOnes >= 10;
        _syncOnes = bit ? Math.Min(_syncOnes + 1, 10) : 0;
        var inSync = _syncOnes == 10;
        SetSync(inSync);
        if (inSync)
        {
            _bytePhase = 0;
            _byteValue = 0;
            return;
        }
        if (wasInSync)
        {
            _bytePhase = 0;
            _byteValue = 0;
        }
        _byteValue = ((_byteValue << 1) | (bit ? 1 : 0)) & 0xFF;
        if (++_bytePhase != 8) return;

        _bytePhase = 0;
        _via.PortAInput = (byte)_byteValue;
        SignalByteReady();
    }

    internal void Reset()
    {
        HeadPosition = Track18HalfTrackSlot;
        _lastPhase = _via.PortBOutput & 0x03;
        _cellPhase = 0;
        ResetReadState();
        _lastMotorOn = MotorOn;
        _spinUpCyclesRemaining = 0;
        _via.SetCa1(true);
        SetWriteProtectInput();
        SetSync(false);
    }

    private void OnPortBOutputChanged(byte output)
    {
        var motorOn = (output & 0x04) != 0;
        if (motorOn != _lastMotorOn)
        {
            _lastMotorOn = motorOn;
            _spinUpCyclesRemaining = motorOn && CurrentTrack is not null ? SpinUpApproximationCycles : 0;
            ResetReadState();
            _via.SetCa1(true);
            SetSync(false);
        }

        var phase = output & 0x03;
        var previousIndex = Array.IndexOf(StepPhases, _lastPhase);
        var nextIndex = Array.IndexOf(StepPhases, phase);
        if (nextIndex == (previousIndex + 1) % StepPhases.Length)
            HeadPosition = Math.Min(HeadPosition + 1, 83);
        else if (nextIndex == (previousIndex + StepPhases.Length - 1) % StepPhases.Length)
            HeadPosition = Math.Max(HeadPosition - 1, 0);
        _lastPhase = phase;
    }

    private void ResetReadState()
    {
        _cellPhase = 0;
        _writeBitCount = 0;
        _writeByte = 0;
        _lastWriteMode = false;
        ResetFramingState();
    }

    private void ResetFramingState()
    {
        _bytePhase = 0;
        _byteValue = 0;
        _syncOnes = 0;
        _byteReadyPulse = false;
    }

    private void SetSync(bool level)
    {
        var input = level ? (byte)(_via.PortBInput & 0x7F) : (byte)(_via.PortBInput | 0x80);
        _via.PortBInput = input;
    }

    private void SetWriteProtectInput()
    {
        var input = _writeProtected ? (byte)(_via.PortBInput & 0xEF) : (byte)(_via.PortBInput | 0x10);
        _via.PortBInput = input;
    }

    private bool IsWriteMode => !_writeProtected && _via.PortADirection == 0xFF && _via.Cb2OutputEnabled && !_via.Cb2;

    private void WriteCell(Commodore1541Track track)
    {
        if (_writeBitCount == 0) _writeByte = _via.PortAOutput;
        track.WriteBit((_writeByte & 0x80) != 0);
        _writeByte = (_writeByte << 1) & 0xFF;
        if (++_writeBitCount != 8) return;
        _writeBitCount = 0;
        SignalByteReady();
    }

    private void SignalByteReady()
    {
        _via.SetCa1(false); // The 1541 byte-ready input is active low.
        _byteReadyPulse = true;
        ByteReady?.Invoke();
    }
}
