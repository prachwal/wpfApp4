using System.IO;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Machines.AppleLisa;
using WpfApp4.Services;

namespace WpfApp4.Modules.AppleLisa.Services;

public sealed record AppleLisaSaveState(int Version, string ProfileId, long TotalCycles, AppleLisaMachineSnapshot Machine);

/// <summary>Scoped Apple Lisa session. Without a local boot ROM frame stepping remains disabled.</summary>
public sealed partial class AppleLisaEmulatorSession : IRasterMachineSession, IMediaHolder, IEmulatorDiskDrives, IEmulatorHardDiskController, IWavRecordingSession, IAudioStreamAvailability, IDisposable
{
    /// <summary>
    /// Version 2 masks the two MMU latch values of an older state (see <see cref="Migrate"/>): before the user context became
    /// one number in two flip-flops, the file held a whole context number per latch, which can be 2 or 3. Version 3 adds the
    /// floppy controller's own state to the bus snapshot; version 4 adds the ProFile/Widget hard drive state (nullable for
    /// older snapshots).
    /// </summary>
    private const int SaveStateVersion = 4;
    private const int OldestSupportedSaveStateVersion = 1;
    private const int MaxStateBytes = 32 * 1024 * 1024;
    /// <summary>A Disk Copy 4.2 400K image with its tag area is about 410 KB.</summary>
    private const long MaxDiskFileBytes = 1_000_000;
    private const long MaxHardDiskFileBytes = 12_000_000;
    /// <summary>The one Sony 400K drive; any other index is refused.</summary>
    public const int DriveCount = 1;
    private const string DiskSlot = "disk-0";
    private const string HardDiskSlot = "hdd-0";
    private readonly Lock _sync = new();
    private readonly HashSet<uint> _breakpoints = [];
    private readonly Func<string, string?> _findRom;
    private readonly ILocalizationService _localization;
    private readonly ILogger _logger;
    private readonly SccSerialPort _serialPort = new();
    private readonly WavStreamRecorder _wavRecorder = new();
    private AppleLisaProfile _profile;
    private AppleLisaMachine _machine;
    private bool _hasRom;
    private bool _relativeMouseMode;
    private double _relAccumX, _relAccumY;
    private long _frameVersion;
    private readonly LisaPointerServo _pointerServo = new();
    /// <summary>What the file in the drive is: its image, host path, whether it may be written back and the version the file had when it was read.</summary>
    private LisaDiskImage? _disk;
    private string? _diskPath;
    private bool _diskWritable;
    private MediaFileVersion? _diskVersion;
    private LisaProFileImage? _hardDisk;
    private string? _hardDiskPath;
    private bool _hardDiskWritable;
    private MediaFileVersion? _hardDiskVersion;

    public AppleLisaEmulatorSession(ILocalizationService localization, ILogger<AppleLisaEmulatorSession>? logger = null)
        : this(localization, FindLocalRom, logger) { }
    internal AppleLisaEmulatorSession(ILocalizationService localization, Func<string, string?> findRom, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(localization); ArgumentNullException.ThrowIfNull(findRom);
        _logger = logger ?? NullLogger.Instance;
        _localization = localization; _findRom = findRom; _profile = AppleLisaProfile.All[0]; _machine = CreateMachine(_profile, out _hasRom);
        MediaLocks.Register(this);
        Profiles = [.. AppleLisaProfile.All.Select(profile => new EmulatorProfileInfo(profile.Id, localization.GetString(profile.DisplayNameKey)))];
    }
    /// <summary>The cable of serial port A (SCC channel A) to the shared panel.</summary>
    public SerialSocket SerialSocket { get; } = new();
    internal AppleLisaMachine Machine { get { lock (_sync) return _machine; } }
    public int FrameWidth => AppleLisaProfile.Width;
    public int FrameHeight => AppleLisaProfile.Height;
    public int FramesPerSecond => 60;
    public int ClockHz => AppleLisaProfile.CpuClockHz;
    public string CpuArchitecture => "Motorola 68000 + Lisa MMU";
    public uint MaximumDebugAddress => AppleLisaBus.AddressMask;
    public int SampleRate => LisaAudio.SampleRate;
    public bool HasAudioStream => true;
    public bool IsRecordingWav => _wavRecorder.IsRecording;
    public int ReadSamples(Span<short> destination)
    {
        lock (_sync)
        {
            int read = _machine.Audio.ReadSamples(destination);
            if (read > 0 && _wavRecorder.IsRecording) _wavRecorder.WriteSamples(destination[..read]);
            return read;
        }
    }
    public void StartWavRecording(string filePath) => _wavRecorder.Start(filePath, SampleRate);
    public string? StopWavRecording() => _wavRecorder.Stop();
    public void Dispose()
    {
        lock (MediaLocks.Sync) lock (_sync) { WriteBackOrBeside(); WriteBackHardDiskOrBeside(); MediaLocks.Unregister(this); ResetSerialTransportUnsafe(); }
        _serialPort.Dispose(); _wavRecorder.Dispose();
    }
    public long TotalCycles { get; private set; }
    public bool BreakpointHit { get; private set; }
    public bool HasRom => _hasRom;
    public IReadOnlyList<WpfApp4.Emu.Abstractions.Configuration.Machines.RomFileSpec> SystemRomFiles(string profileId) =>
        [new("boot", [$"applelisa/{AppleLisaProfile.All.First(p => p.Id == profileId).RomFileName}"])];
    public bool SystemRomExists(string path) => LocalRomFiles.ExistsInParents(path);
    public IReadOnlyList<EmulatorProfileInfo> Profiles { get; }
    public string SelectedProfileId => _profile.Id;
    public string? FormatRegisters(IReadOnlyList<CpuRegisterSnapshot> registers) =>
        string.Join("  ", registers.Where(register => register.Name is "PC" or "SR").Select(register => $"{register.Name}={register.Value:X8}"));

    public bool SelectProfile(string profileId)
    {
        AppleLisaProfile? profile = AppleLisaProfile.All.FirstOrDefault(candidate => candidate.Id.Equals(profileId, StringComparison.OrdinalIgnoreCase));
        if (profile is null) return false;
        lock (_sync) { ResetSerialTransportUnsafe(); ResetPointerUnsafe(); _profile = profile; _machine = CreateMachine(profile, out _hasRom); TotalCycles = 0; BreakpointHit = false; _frameVersion++; return true; }
    }
    public void PowerCycle() { lock (_sync) { ResetSerialTransportUnsafe(); ResetPointerUnsafe(); _machine = CreateMachine(_profile, out _hasRom); TotalCycles = 0; BreakpointHit = false; _frameVersion++; } }
    public void Reset() { lock (_sync) { ResetSerialTransportUnsafe(); ResetPointerUnsafe(); _machine.Reset(); _machine.RefreshFrame(); TotalCycles = 0; BreakpointHit = false; _frameVersion++; } }
    public bool StepFrame()
    {
        lock (_sync)
        {
            ServeSerialUnsafe();
            BreakpointHit = false;
            if (!_hasRom) return false;
            long budget = AppleLisaProfile.CpuClockHz / 60;
            long cycles = 0;
            while (cycles < budget)
            {
                long step = _breakpoints.Count == 0 ? _machine.Machine.Run(budget - cycles, CancellationToken.None).CyclesExecuted : _machine.Machine.RunInstruction();
                if (step <= 0) break;
                cycles += step;
                BreakpointHit = _breakpoints.Contains(_machine.Machine.Cpu.ProgramCounter);
                if (BreakpointHit) break;
            }
            TotalCycles += cycles; ServePointerUnsafe(); _machine.RefreshFrame(); _frameVersion++;
            return BreakpointHit;
        }
    }
    public void StepInstruction()
    { lock (_sync) { ServeSerialUnsafe(); if (!_hasRom) return; TotalCycles += _machine.Machine.RunInstruction(); ServePointerUnsafe(); _machine.RefreshFrame(); _frameVersion++; } }
    /// <summary>
    /// Types text as key-down events for the keyboard COPS: every character goes in as the $80 event prefix plus its
    /// <see cref="LisaKeyboard"/> code, two bytes that the next clock slices hand to the VIA (ORA + CA1); the ROM's reader
    /// stores the code at $01B2. Keys are not sent while the host still drives port A or before the COPS has acknowledged a
    /// command, so nothing is lost by calling this at any time. Digits, letters, Enter, Escape, Space, Backspace and the four
    /// arrow characters are mapped; anything else is skipped.
    /// </summary>
    public bool TypeText(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        lock (_sync)
        {
            if (!_hasRom) return false;
            int accepted = 0;
            foreach (char character in text)
            {
                if (!LisaKeyboard.TryMap(character, out byte code)) continue;
                bool shift = LisaKeyboard.NeedsShift(character);
                if (shift && !_machine.TryQueueKeyEvent((byte)(LisaKeyboard.KeyDown | LisaKeyboard.KeyShift))) break;
                if (!_machine.TryQueueKeyEvent(code)) break;
                _ = _machine.TryQueueKeyEvent(LisaKeyboard.Release(code));
                if (shift) _ = _machine.TryQueueKeyEvent(LisaKeyboard.KeyShift);
                accepted++;
            }
            return accepted > 0;
        }
    }

    /// <summary>Queues a held or released key through the Lisa keyboard COPS.</summary>
    public bool SendKeyEvent(byte keyCode, bool pressed)
    {
        lock (_sync)
        {
            if (!_hasRom) return false;
            byte eventCode = pressed ? keyCode : LisaKeyboard.Release(keyCode);
            return _machine.TryQueueKeyEvent(eventCode);
        }
    }

    /// <summary>
    /// Relative pointer motion and the left button through the keyboard COPS: a [$00, dx, dy] packet (the ROM scales it with
    /// its own acceleration) plus the button event. The deltas are COPS counts, not pixels: one count is one pixel vertically
    /// and one and a half horizontally whenever the ROM's fast branch takes over. A call with no motion sends only the
    /// button, so <c>set_mouse</c> with a zero delta is a plain click. False when there is no ROM.
    /// </summary>
    public bool SetMouse(int deltaX, int deltaY, bool leftButton)
    {
        lock (_sync)
        {
            if (!_hasRom) return false;
            _pointerServo.Cancel();
            bool moved = deltaX == 0 && deltaY == 0 || _machine.TryQueueMouse(deltaX, deltaY);
            return moved & _machine.TryQueueButton(leftButton);
        }
    }

    /// <summary>
    /// The pointer's only button, queued when the state changes: a press makes the ROM's hit loop return the id of the
    /// panel region under the pointer (and clears its "pointer armed" flag), a release arms it again. It does not touch an
    /// absolute move in progress (a click must not stop the cursor) and it sends no packet of its own.
    /// </summary>
    public bool SetPointerButton(bool leftButton)
    {
        lock (_sync) return _hasRom && _machine.TryQueueButton(leftButton);
    }

    /// <summary>The pointer the boot ROM keeps in low RAM ($486/$488), in screen pixels.</summary>
    public EmulatorPointerPosition GetPointerPosition()
    {
        lock (_sync)
        {
            bool button = _machine.Bus.Cops.ButtonDown;
            if (!_hasRom || !_machine.TryReadPointerPosition(out int x, out int y, out _))
                return new(false, 0, 0, button, AppleLisaProfile.Width, AppleLisaProfile.Height, false, null, null, false, false, "none");
            return new(true, x, y, button, AppleLisaProfile.Width, AppleLisaProfile.Height, _pointerServo.Active,
                _pointerServo.Active || _pointerServo.Reached || _pointerServo.TimedOut ? _pointerServo.TargetX : null,
                _pointerServo.Active || _pointerServo.Reached || _pointerServo.TimedOut ? _pointerServo.TargetY : null,
                _pointerServo.Reached, _pointerServo.TimedOut, "RAM $486/$488");
        }
    }

    /// <summary>
    /// Absolute pointer move: the ROM keeps the cursor itself in low RAM, so the goal goes to the servo, which reads the
    /// position back every frame and feeds it packets until it is reached. False before the ROM has set the pointer up.
    /// </summary>
    public bool MovePointerTo(int x, int y, bool leftButton)
    {
        lock (_sync)
        {
            if (!_hasRom || !_machine.TryReadPointerPosition(out _, out _, out _)) return false;
            _pointerServo.MoveTo(x, y);
            _ = _machine.TryQueueButton(leftButton);
            return true;
        }
    }

    /// <summary>
    /// The host pointer moved over the picture: steer the ROM's cursor to that pixel instead of sending counts, because the
    /// ROM scales them (1.5x horizontally) and the two pointers would drift apart. False before the pointer is set up.
    /// </summary>
    public bool IsRelativePointerMode { get { lock (_sync) return _relativeMouseMode; } }

    /// <summary>
    /// Direct relative mouse deltas for OS mode (when the guest no longer updates the boot ROM's $486/$488 cursor).
    /// </summary>
    public bool QueueRelativeMouse(double deltaX, double deltaY)
    {
        lock (_sync)
        {
            if (!_hasRom) return false;
            _relAccumX += deltaX;
            _relAccumY += deltaY;
            int dx = (int)Math.Truncate(_relAccumX);
            int dy = (int)Math.Truncate(_relAccumY);
            _relAccumX -= dx;
            _relAccumY -= dy;
            return (dx == 0 && dy == 0) || _machine.TryQueueMouse(dx, dy);
        }
    }

    public bool FollowPointer(int x, int y)
    {
        lock (_sync)
        {
            if (!_hasRom || _relativeMouseMode || (!_pointerServo.Active && !_machine.TryReadPointerPosition(out _, out _, out _))) return false;
            _pointerServo.Follow(x, y);
            return true;
        }
    }

    /// <summary>One frame of the absolute move: at most one packet, and only once the COPS queue has drained again.</summary>
    private void ServePointerUnsafe()
    {
        if (!_pointerServo.Active) return;
        if (!_machine.TryReadPointerPosition(out int x, out int y, out int threshold)) { _pointerServo.Cancel(); return; }
        if (_pointerServo.Step(x, y, threshold, _machine.Bus.Cops.HasWork, out int deltaX, out int deltaY))
            _ = _machine.TryQueueMouse(deltaX, deltaY);
        else if (_pointerServo.Stalled)
            _relativeMouseMode = true;
    }

    private void ResetPointerUnsafe()
    {
        _pointerServo.Cancel();
        _relativeMouseMode = false;
        _relAccumX = _relAccumY = 0;
    }

    public string ReadScreenText() => string.Empty;
    public bool TryRender(ref long lastVersion, Span<uint> bgra)
    {
        if (bgra.Length != FrameWidth * FrameHeight) throw new ArgumentException("Frame must be 720x364.", nameof(bgra));
        lock (_sync) { if (lastVersion == _frameVersion) return false; _machine.CopyFrameTo(bgra); lastVersion = _frameVersion; return true; }
    }
    public byte[] SaveState()
    { lock (_sync) return JsonSerializer.SerializeToUtf8Bytes(new AppleLisaSaveState(SaveStateVersion, _profile.Id, TotalCycles, _machine.Capture())); }
    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length > MaxStateBytes) throw new InvalidDataException("Lisa save state is too large.");
        AppleLisaSaveState? state = JsonSerializer.Deserialize<AppleLisaSaveState>(data);
        AppleLisaProfile? profile = state is null ? null : AppleLisaProfile.All.FirstOrDefault(candidate => candidate.Id == state.ProfileId);
        if (state is not { Machine: not null } loaded || profile is null || loaded.TotalCycles < 0
            || loaded.Version is < OldestSupportedSaveStateVersion or > SaveStateVersion)
            throw new InvalidDataException("Not an Apple Lisa save state.");
        AppleLisaMachine machine = CreateMachine(profile, out bool hasRom); machine.Restore(Migrate(loaded.Machine, loaded.Version));
        lock (_sync) { ResetSerialTransportUnsafe(); ResetPointerUnsafe(); _profile = profile; _machine = machine; _hasRom = hasRom; TotalCycles = state.TotalCycles; BreakpointHit = false; _frameVersion++; }
    }
    /// <summary>
    /// Brings a state written by an older build up to the current meaning. Version 1 stored the user context as a whole
    /// number per latch (<c>LisaMmu.Restore</c> accepts only 0 or 1 now, because each latch carries one bit of the single
    /// two-bit context), so the extra bits are dropped exactly as the hardware's two flip-flops do; every other field means
    /// the same thing in both versions.
    /// </summary>
    private static AppleLisaMachineSnapshot Migrate(AppleLisaMachineSnapshot state, int version) => version >= 2 ? state : state with
    {
        Bus = state.Bus with
        {
            Mmu = state.Bus.Mmu with
            {
                Segment1Context = (byte)(state.Bus.Mmu.Segment1Context & 1),
                Segment2Context = (byte)(state.Bus.Mmu.Segment2Context & 1),
            },
        },
    };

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
        lock (_sync)
        {
            byte[] result = new byte[length];
            for (int i = 0; i < length; i++) { result[i] = _machine.Bus.ReadByte(address + (uint)i, M68kFunctionCode.SupervisorData); _ = _machine.Bus.ConsumeBusError(); }
            return result;
        }
    }
    public string DisassembleAt(uint address, int instructionCount)
    {
        lock (_sync) return Disassembler68000.Disassemble(address, instructionCount, a => { byte value = _machine.Bus.ReadByte(a, M68kFunctionCode.SupervisorProgram); _ = _machine.Bus.ConsumeBusError(); return value; }, _machine.Machine.Cpu.ProgramCounter, _breakpoints);
    }
    public bool ToggleBreakpoint(uint address) { lock (_sync) { if (_breakpoints.Add(address)) return true; _breakpoints.Remove(address); return false; } }
    public void ClearBreakpoints() { lock (_sync) _breakpoints.Clear(); }
    public IReadOnlyList<uint> GetBreakpoints() { lock (_sync) return [.. _breakpoints.Order()]; }

    private void ServeSerialUnsafe()
    {
        if (SerialSocket.Link?.AttachedId is null)
        {
            ResetSerialTransportUnsafe();
            return;
        }
        _serialPort.Bind(_machine.Bus.Scc, _machine.TryReceiveSccByte);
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
    private AppleLisaMachine CreateMachine(AppleLisaProfile profile, out bool hasRom)
    {
        byte[] rom = ReadRom(profile.RomFileName, out hasRom) ?? new byte[0x4000];
        AppleLisaMachine machine = AppleLisaMachine.Create(profile, rom);
        if (_disk is not null) _ = machine.Bus.Floppy.Insert(_disk); // the medium stays in the drive across a profile change, a power cycle and a state load
        if (_hardDisk is not null) _ = machine.Bus.ProFile.Insert(_hardDisk);
        return machine;
    }
    private byte[]? ReadRom(string fileName, out bool available)
    {
        available = false;
        try { if (_findRom(fileName) is { } path && new FileInfo(path).Length == 0x4000) { available = true; return File.ReadAllBytes(path); } }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return null;
    }
    private static string? FindLocalRom(string fileName)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            string path = Path.Combine(directory.FullName, "roms", "applelisa", fileName);
            if (File.Exists(path)) return path;
            directory = directory.Parent;
        }
        return null;
    }

    /// <summary>The file of the 400K image in the drive, or null. A file without the read-only attribute is claimed for writing (one drive in all machines); a read-only file may be shared and its disk is write protected.</summary>
    public string? MountedDiskPath { get { lock (_sync) return _diskPath; } }
    public string? LastError { get; private set; }
    public string? HardDiskError { get; private set; }
    public EmulatorHardDisk? HardDisk
    {
        get
        {
            lock (_sync)
            {
                string kind = _profile.HasWidget ? "Widget 10 MB" : "ProFile";
                if (_hardDisk is null || _hardDiskPath is null)
                    return new EmulatorHardDisk(null, false, false, kind);
                return new EmulatorHardDisk(Path.GetFileName(_hardDiskPath), _hardDiskWritable, true, kind);
            }
        }
    }
    public IReadOnlyList<MediaUse> MediaInUse
    {
        get
        {
            lock (_sync)
            {
                List<MediaUse> used = [];
                if (_diskPath is not null) used.Add(new MediaUse(DiskSlot, _diskPath, _diskWritable));
                if (_hardDiskPath is not null) used.Add(new MediaUse(HardDiskSlot, _hardDiskPath, _hardDiskWritable));
                return used;
            }
        }
    }

    public IReadOnlyList<EmulatorDiskDriveStatus> DiskDrives
    {
        get
        {
            lock (_sync) return [new EmulatorDiskDriveStatus(0, _diskPath, _diskWritable, _disk?.Dirty == true)];
        }
    }

    /// <summary>
    /// Puts a 400K image in the drive: false while the drive already holds one (eject it first), when the file is not an
    /// image, or when another machine writes to it. A missing file or a refused read leaves the drive as it was.
    /// </summary>
    public bool InsertDisk(string path, int driveIndex = 0)
    {
        if (string.IsNullOrWhiteSpace(path) || driveIndex != 0) return false;
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            try
            {
                string full = Path.GetFullPath(path);
                FileInfo info = new(full);
                bool writable = !info.IsReadOnly;
                MediaLocks.Claim(this, DiskSlot, full, writable);
                if (info.Length > MaxDiskFileBytes) throw new InvalidDataException("Apple Lisa disk image is too large.");
                if (_machine.Bus.Floppy.DiskInserted) { LastError = _localization.GetString("AppleLisa_DriveOccupied"); return false; }
                if (_disk is not null) WriteBack(); // a failed write keeps the slot's disk; the new file stays unread
                LisaDiskImage image = LisaDiskImage.Load(File.ReadAllBytes(full));
                MediaFileVersion version = MediaFileVersion.Of(full);
                image.WriteProtected = !writable;
                _ = _machine.Bus.Floppy.Insert(image);
                _disk = image; _diskPath = full; _diskWritable = writable; _diskVersion = version; LastError = null;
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
        if (driveIndex != 0) return false;
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            try
            {
                WriteBack();
                _ = _machine.Bus.Floppy.Eject();
                ClearSlotUnsafe(); LastError = null;
                return true;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { LastError = exception.Message; return false; }
        }
    }

    /// <summary>Writes the disk back to its file if it has unsaved writes; the disk stays in the drive.</summary>
    public bool SaveDisk(int driveIndex = 0)
    {
        if (driveIndex != 0) return false;
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (_disk is null) { LastError = _localization.GetString("AppleLisa_NoDisk"); return false; }
            try { WriteBack(); LastError = null; return true; }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { LastError = exception.Message; return false; }
        }
    }

    private void ClearSlotUnsafe() { _disk = null; _diskPath = null; _diskWritable = false; _diskVersion = null; }

    // A file changed outside is never overwritten: MediaFileVersion names a new file beside it and the drive carries on there.
    private void WriteBack()
    {
        if (_disk is not { Dirty: true } image || _diskPath is null || !_diskWritable) return;
        MediaFileVersion version = _diskVersion ?? MediaFileVersion.Unseen();
        string target = version.PathToWrite(_diskPath);
        File.WriteAllBytes(target, image.ToFileBytes());
        version.Wrote(_diskPath, target);
        _diskVersion = version; _diskPath = target;
        image.ClearDirty();
    }

    // Where nobody can answer a failure (the session closes): the writes go to a file beside the original.
    private void WriteBackOrBeside()
    {
        try { WriteBack(); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            if (_disk is not { Dirty: true } image || _diskPath is null) return;
            try
            {
                string target = MediaFileVersion.Unseen().PathToWrite(_diskPath);
                File.WriteAllBytes(target, image.ToFileBytes());
                _diskVersion?.Wrote(_diskPath, target);
                LogWrittenBeside(_diskPath, target); _diskPath = target; image.ClearDirty();
            }
            catch (Exception fallback) when (fallback is IOException or UnauthorizedAccessException) { LogWriteFailed(fallback, _diskPath); }
        }
    }

    public bool InsertHardDisk(string filePath, bool writable)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return false;
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            try
            {
                string full = Path.GetFullPath(filePath);
                FileInfo info = new(full);
                bool effectiveWritable = writable && !info.IsReadOnly;
                MediaLocks.Claim(this, HardDiskSlot, full, effectiveWritable);
                if (info.Length > MaxHardDiskFileBytes) throw new InvalidDataException("Apple Lisa ProFile image is too large.");
                if (_machine.Bus.ProFile.DriveAttached) { HardDiskError = _localization.GetString("AppleLisa_HardDiskOccupied"); return false; }
                if (_hardDisk is not null) WriteBackHardDisk();
                LisaProFileImage image = LisaProFileImage.Load(File.ReadAllBytes(full), _profile.HasWidget);
                MediaFileVersion version = MediaFileVersion.Of(full);
                image.WriteProtected = !effectiveWritable;
                _ = _machine.Bus.ProFile.Insert(image);
                _hardDisk = image; _hardDiskPath = full; _hardDiskWritable = effectiveWritable; _hardDiskVersion = version; HardDiskError = null;
                return true;
            }
            catch (MediaInUseException) { HardDiskError = MediaInUseException.MessageKey; return false; }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
            { HardDiskError = exception.Message; return false; }
        }
    }

    public bool EjectHardDisk()
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            try
            {
                WriteBackHardDisk();
                _ = _machine.Bus.ProFile.Eject();
                _hardDisk = null; _hardDiskPath = null; _hardDiskWritable = false; _hardDiskVersion = null;
                HardDiskError = null;
                return true;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { HardDiskError = exception.Message; return false; }
        }
    }

    private void WriteBackHardDisk()
    {
        if (_hardDisk is not { Dirty: true } image || _hardDiskPath is null || !_hardDiskWritable) return;
        MediaFileVersion version = _hardDiskVersion ?? MediaFileVersion.Unseen();
        string target = version.PathToWrite(_hardDiskPath);
        File.WriteAllBytes(target, image.ToFileBytes());
        version.Wrote(_hardDiskPath, target);
        _hardDiskVersion = version; _hardDiskPath = target;
        image.ClearDirty();
    }

    private void WriteBackHardDiskOrBeside()
    {
        try { WriteBackHardDisk(); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            if (_hardDisk is not { Dirty: true } image || _hardDiskPath is null) return;
            try
            {
                string target = MediaFileVersion.Unseen().PathToWrite(_hardDiskPath);
                File.WriteAllBytes(target, image.ToFileBytes());
                _hardDiskVersion?.Wrote(_hardDiskPath, target);
                LogWrittenBeside(_hardDiskPath, target); _hardDiskPath = target; image.ClearDirty();
            }
            catch (Exception fallback) when (fallback is IOException or UnauthorizedAccessException) { LogWriteFailed(fallback, _hardDiskPath); }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Apple Lisa disk {Path} refused its unsaved writes; they were written to {ConflictPath}.")]
    private partial void LogWrittenBeside(string path, string conflictPath);

    [LoggerMessage(Level = LogLevel.Error, Message = "Apple Lisa disk {Path} refused its unsaved writes, and no conflict file could be written.")]
    private partial void LogWriteFailed(Exception exception, string path);
}
