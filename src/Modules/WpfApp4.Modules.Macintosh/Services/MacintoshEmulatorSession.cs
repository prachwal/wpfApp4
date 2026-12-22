using System.IO;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Machines.Macintosh;
using WpfApp4.Services;

namespace WpfApp4.Modules.Macintosh.Services;

public sealed record MacintoshSaveState(int Version, string ProfileId, long TotalCycles, MacintoshMachineSnapshot Machine);

/// <summary>Scoped host session for the tested Macintosh overlay/VIA/monochrome video MVP.</summary>
public sealed partial class MacintoshEmulatorSession : IRasterMachineSession, IMediaHolder, IEmulatorDiskDrives, IEmulatorPointerPosition, IWavRecordingSession, IAudioStreamAvailability, IDisposable
{
    private const int SaveStateVersion = 1;
    private const int MaxStateBytes = 8 * 1024 * 1024;
    private const long MaxDiskFileBytes = 1_000_000; // 800K image + DiskCopy 4.2 header and tags is about 838 KB
    private readonly Lock _sync = new();
    private readonly HashSet<uint> _breakpoints = [];
    private readonly Func<string, string?> _findRom;
    private readonly ILocalizationService _localization;
    private readonly ILogger _logger;
    private MacintoshProfile _profile;
    private MacintoshMachine _machine;
    private bool _hasRom;
    private long _frameVersion;
    private readonly WavStreamRecorder _wavRecorder = new();
    private readonly SccSerialPort _serialPort = new();
    /// <summary>What the file in one drive is: its image, host path, whether it may be written back and the version the file had when it was read.</summary>
    private sealed class FloppySlot
    {
        public MacDiskImage? Image;
        public string? Path;
        public bool Writable;
        public MediaFileVersion? Version;
        public void Clear() { Image = null; Path = null; Writable = false; Version = null; }
    }
    public const int DriveCount = 2; // the internal drive and the one on the external connector
    private readonly FloppySlot[] _slots = [new(), new()];

    public MacintoshEmulatorSession(ILocalizationService localization, ILogger<MacintoshEmulatorSession>? logger = null) : this(localization, FindLocalRom, logger) { }

    internal MacintoshEmulatorSession(ILocalizationService localization, Func<string, string?> findRom, ILogger? logger = null)
    {
        _logger = logger ?? NullLogger.Instance;
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(findRom);
        _localization = localization; _findRom = findRom; _profile = MacintoshProfile.All[0]; _machine = CreateMachine(_profile, out _hasRom);
        MediaLocks.Register(this);
        Profiles = [.. MacintoshProfile.All.Select(profile => new EmulatorProfileInfo(profile.Id, localization.GetString(profile.DisplayNameKey)))];
    }

    public int FrameWidth => MacVideoAudio.Width;
    public int FrameHeight => MacVideoAudio.Height;
    public int FramesPerSecond => 60;
    public int ClockHz => MacintoshProfile.CpuClockHz;
    public string CpuArchitecture => "Motorola 68000";
    public uint MaximumDebugAddress => MacintoshBus.AddressMask;
    public int SampleRate => MacVideoAudio.AudioSampleRate;
    public bool HasAudioStream => true;
    public SerialSocket SerialSocket { get; } = new();
    public bool IsRecordingWav => _wavRecorder.IsRecording;
    public int ReadSamples(Span<short> destination)
    {
        lock (_sync)
        {
            int read = _machine.VideoAudio.ReadSamples(destination);
            if (read > 0 && _wavRecorder.IsRecording) _wavRecorder.WriteSamples(destination[..read]);
            return read;
        }
    }
    public void StartWavRecording(string filePath) => _wavRecorder.Start(filePath, SampleRate);
    public string? StopWavRecording() => _wavRecorder.Stop();
    public void Dispose()
    {
        lock (MediaLocks.Sync) lock (_sync) { _machine.Iwm.FlushWrites(); for (int i = 0; i < DriveCount; i++) WriteBackOrBeside(i); MediaLocks.Unregister(this); }
        ResetSerialTransportUnsafe(); _serialPort.Dispose(); _wavRecorder.Dispose();
    }
    public long TotalCycles { get; private set; }
    public bool BreakpointHit { get; private set; }
    public IReadOnlyList<WpfApp4.Emu.Abstractions.Configuration.Machines.RomFileSpec> SystemRomFiles(string profileId) =>
        [new("system", [$"macintosh/{MacintoshProfile.All.First(p => p.Id == profileId).RomFileName}"])];
    public bool SystemRomExists(string path) => LocalRomFiles.ExistsInParents(path);
    public IReadOnlyList<EmulatorProfileInfo> Profiles { get; }
    public string SelectedProfileId => _profile.Id;
    public string? FormatRegisters(IReadOnlyList<CpuRegisterSnapshot> registers) =>
        string.Join("  ", registers.Where(register => register.Name is "PC" or "SR").Select(register => $"{register.Name}={register.Value:X8}"));

    public bool SelectProfile(string profileId)
    {
        MacintoshProfile? profile = MacintoshProfile.All.FirstOrDefault(candidate => candidate.Id.Equals(profileId, StringComparison.OrdinalIgnoreCase));
        if (profile is null) return false;
        lock (_sync) { ResetSerialTransportUnsafe(); _machine.Iwm.FlushWrites(); _profile = profile; _machine = CreateMachine(profile, out _hasRom); TotalCycles = 0; BreakpointHit = false; _frameVersion++; return true; }
    }
    public void PowerCycle() { lock (_sync) { ResetSerialTransportUnsafe(); _machine.Iwm.FlushWrites(); _machine = CreateMachine(_profile, out _hasRom); TotalCycles = 0; BreakpointHit = false; _frameVersion++; } }
    public void Reset() { lock (_sync) { ResetSerialTransportUnsafe(); _machine.Reset(); _machine.RefreshFrame(); TotalCycles = 0; BreakpointHit = false; _frameVersion++; } }
    public bool StepFrame()
    {
        lock (_sync)
        {
            ServeSerialUnsafe();
            ServoPointerUnsafe();
            BreakpointHit = false;
            const long frameBudget = MacintoshProfile.CpuClockHz / 60;
            long cycles = 0;
            if (_breakpoints.Count == 0)
            {
                _machine.AdvanceFrame();
                cycles = frameBudget;
            }
            else while (cycles < frameBudget)
            {
                long step = _machine.Machine.RunInstruction();
                if (step <= 0) break;
                cycles += step;
                _machine.Mouse.Advance(step);
                BreakpointHit = _breakpoints.Contains(_machine.Machine.Cpu.ProgramCounter);
                if (BreakpointHit) break;
            }
            TotalCycles += cycles;
            if (_breakpoints.Count != 0) _machine.RefreshFrame();
            _frameVersion++;
            return BreakpointHit;
        }
    }
    public void StepInstruction() { lock (_sync) { ServeSerialUnsafe(); long step = _machine.Machine.RunInstruction(); TotalCycles += step; _machine.Mouse.Advance(step); _machine.RefreshFrame(); _frameVersion++; } }
    public bool TypeText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        lock (_sync) return _machine.Keyboard.TypeText(text);
    }
    public void SendKey(byte keyCode, bool pressed)
    {
        lock (_sync) _machine.Keyboard.SendKey(keyCode, pressed);
    }
    public bool SetMouse(int deltaX, int deltaY, bool leftButton)
    {
        lock (_sync) { _machine.Mouse.Move(deltaX, deltaY); _machine.Mouse.SetButtons(leftButton); return true; }
    }

    // The System keeps the pointer in the low-memory Point "Mouse" ($0830: v, then h, both words). Reading it needs no ROM hook.
    private const uint MousePointAddress = 0x0830;
    private readonly MacPointerServo _pointerServo = new();
    private bool _pointerButton;

    public EmulatorPointerPosition GetPointerPosition()
    {
        lock (_sync) return PointerPositionUnsafe();
    }

    public bool MovePointerTo(int x, int y, bool leftButton)
    {
        lock (_sync)
        {
            if (!_hasRom) return false;
            _pointerButton = leftButton; _machine.Mouse.SetButtons(leftButton);
            _pointerServo.MoveTo(x, y);
            return true;
        }
    }

    /// <summary>
    /// The host pointer moved: steer the guest pointer to this picture position (pixels) instead of sending counts, because the System
    /// scales fast motion and the two would drift apart. False while the System does not keep a pointer yet (boot, no ROM): the caller sends counts.
    /// </summary>
    public bool FollowPointer(int x, int y)
    {
        lock (_sync)
        {
            if (!_hasRom || !PointerPositionUnsafe().Valid) return false;
            _pointerServo.Follow(x, y);
            return true;
        }
    }

    private EmulatorPointerPosition PointerPositionUnsafe()
    {
        int v = ReadWord(MousePointAddress), h = ReadWord(MousePointAddress + 2);
        // Before the Memory Manager is up (ApplZone $02AA is still 0) RAM is empty; only then is the point believed, and only on the screen or its far edge.
        bool valid = _hasRom && (ReadWord(0x02AA) | ReadWord(0x02AC)) != 0 && (uint)h <= MacVideoAudio.Width && (uint)v <= MacVideoAudio.Height; // an application may clamp the pointer to the far edge itself (h 512, v 342)
        return new(valid, h, v, _pointerButton, MacVideoAudio.Width, MacVideoAudio.Height, _pointerServo.Active,
            _pointerServo.Active || _pointerServo.Reached || _pointerServo.TimedOut ? _pointerServo.TargetX : null,
            _pointerServo.Active || _pointerServo.Reached || _pointerServo.TimedOut ? _pointerServo.TargetY : null,
            _pointerServo.Reached, _pointerServo.TimedOut, "System variable Mouse at $0830");
    }

    private int ReadWord(uint address) => (_machine.Bus.Read(address) << 8) | _machine.Bus.Read(address + 1);

    /// <summary>One frame of a pointer move: read the position and push the next counts.</summary>
    private void ServoPointerUnsafe()
    {
        if (!_pointerServo.Active) return;
        EmulatorPointerPosition position = PointerPositionUnsafe();
        if (!position.Valid) return; // the System is not tracking yet: keep waiting (the servo times out)
        if (_pointerServo.Step(position.X, position.Y, _machine.Mouse.HasPendingMotion, out int dx, out int dy)) _machine.Mouse.Move(dx, dy);
    }

    public string ReadScreenText() => string.Empty;
    public bool TryRender(ref long lastVersion, Span<uint> bgra)
    {
        if (bgra.Length != FrameWidth * FrameHeight) throw new ArgumentException("Frame must be 512x342.", nameof(bgra));
        lock (_sync) { if (lastVersion == _frameVersion) return false; _machine.CopyFrameTo(bgra); lastVersion = _frameVersion; return true; }
    }
    public byte[] SaveState()
    {
        lock (_sync) return JsonSerializer.SerializeToUtf8Bytes(new MacintoshSaveState(SaveStateVersion, _profile.Id, TotalCycles, _machine.Capture()));
    }
    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length > MaxStateBytes) throw new InvalidDataException("Macintosh save state is too large.");
        MacintoshSaveState? state = JsonSerializer.Deserialize<MacintoshSaveState>(data);
        MacintoshProfile? profile = state is null ? null : MacintoshProfile.All.FirstOrDefault(candidate => candidate.Id == state.ProfileId);
        if (state is not { Version: SaveStateVersion, Machine: not null } || profile is null || state.TotalCycles < 0) throw new InvalidDataException("Not a Macintosh save state.");
        MacintoshMachine machine = CreateMachine(profile, out bool hasRom);
        machine.Restore(state.Machine);
        lock (_sync) { ResetSerialTransportUnsafe(); _machine.Iwm.FlushWrites(); _profile = profile; _machine = machine; _hasRom = hasRom; TotalCycles = state.TotalCycles; BreakpointHit = false; _frameVersion++; }
    }
    public IReadOnlyList<CpuRegisterSnapshot> ReadRegisters()
    {
        lock (_sync)
        {
            IDebuggableCpu cpu = (IDebuggableCpu)_machine.Machine.Cpu;
            List<CpuRegisterSnapshot> result = [new("PC", (uint)cpu.GetRegister("PC"), 24), new("SR", (uint)cpu.GetRegister("SR"), 16)];
            for (int i = 0; i < 8; i++) { result.Add(new($"D{i}", (uint)cpu.GetRegister($"D{i}"), 32)); result.Add(new($"A{i}", (uint)cpu.GetRegister($"A{i}"), 32)); }
            return result;
        }
    }
    public byte[] ReadMemory(uint address, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        lock (_sync) { byte[] result = new byte[length]; for (int i = 0; i < length; i++) result[i] = _machine.Bus.Read(address + (uint)i); return result; }
    }
    public string DisassembleAt(uint address, int instructionCount)
    { lock (_sync) return Disassembler68000.Disassemble(address, instructionCount, a => _machine.Bus.Read(a), _machine.Machine.Cpu.ProgramCounter, _breakpoints); }
    public bool ToggleBreakpoint(uint address) { lock (_sync) { if (_breakpoints.Add(address)) return true; _breakpoints.Remove(address); return false; } }
    public void ClearBreakpoints() { lock (_sync) _breakpoints.Clear(); }
    public IReadOnlyList<uint> GetBreakpoints() { lock (_sync) return [.. _breakpoints.Order()]; }

    private MacintoshMachine CreateMachine(MacintoshProfile profile, out bool hasRom)
    {
        hasRom = TryReadRom(profile, out byte[]? bytes);
        byte[] rom = hasRom ? bytes! : new byte[profile.RomBytes];
        MacintoshMachine machine = MacintoshMachine.Create(profile, rom, MacRtc.SecondsSince1904(DateTime.Now));
        for (int i = 0; i < DriveCount; i++)
        {
            int index = i; // the ROM ejects through the drive command, so each drive reports back to its own slot
            if (_slots[i].Image is { } image) machine.DriveAt(i).Insert(image, !_slots[i].Writable);
            machine.DriveAt(i).DiskChanged += () => OnDriveDiskChanged(index);
        }
        return machine;
    }
    internal MacintoshMachine Machine { get { lock (_sync) return _machine; } }
    private void ServeSerialUnsafe()
    {
        if (SerialSocket.Link?.AttachedId is null)
        {
            SerialSocket.Serve((object?)null, _ => static () => { }, _ => false);
            _serialPort.Unbind();
            return;
        }
        _serialPort.Bind(_machine.Scc, _machine.TryReceiveSccByte);
        _serialPort.WirePlug = SerialSocket.Link.AttachedPeripheral<ISerialWirePlug>() is not null;
        SerialSocket.Serve(_serialPort,
            receive => { _serialPort.FarReceived += receive; return () => _serialPort.FarReceived -= receive; },
            _serialPort.TrySendToComputer);
        _serialPort.PumpReceiveQueue();
    }
    private void ResetSerialTransportUnsafe()
    {
        SerialSocket.Serve((object?)null, _ => static () => { }, _ => false);
        _serialPort.Unbind();
    }
    public bool HasRom { get { lock (_sync) return _hasRom; } }

    /// <summary>The 400K/800K image in the internal drive. A file without the read-only attribute is claimed for writing (one drive in all machines); a read-only file may be shared and the disk is write protected.</summary>
    public string? MountedDiskPath { get { lock (_sync) return _slots[0].Path; } }
    public string? LastError { get; private set; }
    public IReadOnlyList<MediaUse> MediaInUse
    {
        get { lock (_sync) return [.. _slots.Select((slot, index) => (slot, index)).Where(pair => pair.slot.Path is not null).Select(pair => new MediaUse($"disk-{pair.index}", pair.slot.Path!, pair.slot.Writable))]; }
    }

    public IReadOnlyList<EmulatorDiskDriveStatus> DiskDrives
    {
        get
        {
            lock (_sync)
            {
                _machine.Iwm.FlushWrites();
                return [.. _slots.Select((slot, index) => new EmulatorDiskDriveStatus(index, slot.Path, slot.Writable, slot.Image?.Dirty == true))];
            }
        }
    }

    /// <summary>The file in a drive (0 = internal, 1 = external), or null.</summary>
    public string? DiskPathOf(int driveIndex) { lock (_sync) return driveIndex is >= 0 and < DriveCount ? _slots[driveIndex].Path : null; }

    public bool InsertDisk(string path, int driveIndex = 0)
    {
        if (string.IsNullOrWhiteSpace(path) || driveIndex is < 0 or >= DriveCount) return false;
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            FloppySlot slot = _slots[driveIndex];
            try
            {
                string full = Path.GetFullPath(path);
                FileInfo info = new(full);
                bool writable = !info.IsReadOnly;
                MediaLocks.Claim(this, $"disk-{driveIndex}", full, writable);
                if (info.Length > MaxDiskFileBytes) throw new InvalidDataException("Macintosh disk image is too large.");
                _machine.Iwm.FlushWrites();
                if (slot.Image is not null) WriteBack(driveIndex); // a failed write keeps the old disk in; the new file stays unread
                MacDiskImage image = MacDiskImage.Load(File.ReadAllBytes(full));
                MediaFileVersion version = MediaFileVersion.Of(full);
                _machine.DriveAt(driveIndex).Insert(image, !writable); slot.Image = image; slot.Path = full; slot.Writable = writable; slot.Version = version; LastError = null;
                return true;
            }
            catch (MediaInUseException) { LastError = MediaInUseException.MessageKey; return false; }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
            { LastError = exception.Message; return false; }
        }
    }

    /// <summary>Takes the disk out, writing its unsaved changes to the file first. A failed write keeps the disk in.</summary>
    public bool EjectDisk(int driveIndex = 0)
    {
        if (driveIndex is < 0 or >= DriveCount) return false;
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            try
            {
                _machine.Iwm.FlushWrites();
                WriteBack(driveIndex);
                _machine.DriveAt(driveIndex).Eject(); _slots[driveIndex].Clear(); LastError = null;
                return true;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { LastError = exception.Message; return false; }
        }
    }

    /// <summary>Writes the disk back to its file if it has unsaved writes; the disk stays in the drive.</summary>
    public bool SaveDisk(int driveIndex = 0)
    {
        if (driveIndex is < 0 or >= DriveCount) return false;
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (_slots[driveIndex].Image is null) { LastError = _localization.GetString("Macintosh_NoDisk"); return false; }
            try { _machine.Iwm.FlushWrites(); WriteBack(driveIndex); LastError = null; return true; }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { LastError = exception.Message; return false; }
        }
    }

    // A file changed outside is never overwritten: MediaFileVersion names a new file beside it and the drive carries on there.
    private void WriteBack(int driveIndex)
    {
        FloppySlot slot = _slots[driveIndex];
        if (slot.Image is not { Dirty: true } image || slot.Path is null || !slot.Writable) return;
        MediaFileVersion version = slot.Version ?? MediaFileVersion.Unseen();
        string target = version.PathToWrite(slot.Path);
        File.WriteAllBytes(target, image.ToFileBytes());
        version.Wrote(slot.Path, target);
        slot.Version = version; slot.Path = target;
        image.ClearDirty();
    }

    // Where nobody can answer a failure (the ROM ejected the disk, the session closes): the writes go to a file beside the original.
    private void WriteBackOrBeside(int driveIndex)
    {
        FloppySlot slot = _slots[driveIndex];
        try { WriteBack(driveIndex); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            if (slot.Image is not { Dirty: true } image || slot.Path is null) return;
            try
            {
                string target = MediaFileVersion.Unseen().PathToWrite(slot.Path);
                File.WriteAllBytes(target, image.ToFileBytes());
                slot.Version?.Wrote(slot.Path, target);
                LogWrittenBeside(slot.Path, target); slot.Path = target; image.ClearDirty();
            }
            catch (Exception fallback) when (fallback is IOException or UnauthorizedAccessException) { LogWriteFailed(fallback, slot.Path); }
        }
    }

    private void OnDriveDiskChanged(int driveIndex)
    {
        // The ROM ejects through a drive command (or the user did); the drive is the truth. The ROM wrote its track first.
        if (_machine.DriveAt(driveIndex).Image is not null) return;
        WriteBackOrBeside(driveIndex);
        _slots[driveIndex].Clear();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Macintosh disk {Path} refused its unsaved writes; they were written to {ConflictPath}.")]
    private partial void LogWrittenBeside(string path, string conflictPath);

    [LoggerMessage(Level = LogLevel.Error, Message = "Macintosh disk {Path} refused its unsaved writes, and no conflict file could be written.")]
    private partial void LogWriteFailed(Exception exception, string path);

    private bool TryReadRom(MacintoshProfile profile, out byte[]? bytes)
    {
        bytes = null;
        try { if (_findRom(profile.RomFileName) is { } path && new FileInfo(path).Length == profile.RomBytes) bytes = File.ReadAllBytes(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return bytes is not null;
    }
    private static string? FindLocalRom(string fileName)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            string path = Path.Combine(directory.FullName, "roms", "macintosh", fileName);
            if (File.Exists(path)) return path;
            directory = directory.Parent;
        }
        return null;
    }
}
