using System.IO;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Machines.AtariSt;
using WpfApp4.Services;
using WpfApp4.Emu.Abstractions.Serial;

namespace WpfApp4.Modules.AtariSt.Services;

public sealed record AtariStSaveState(int Version, string ProfileId, long TotalCycles, AtariStMachineSnapshot Machine,
    string? DiskPath, bool DiskWritable, string? DiskExtension, byte[]? DiskContents, string? AcsiPath = null, bool AcsiWritable = false,
    byte[]? AcsiContents = null, bool AcsiDirty = false,
    string? FloppyBPath = null, bool FloppyBWritable = false, string? FloppyBExtension = null, byte[]? FloppyBContents = null);

public sealed class AtariStEmulatorSession : IRasterMachineSession, IMediaHolder, IWavRecordingSession, IEmulatorPrinterNotifications, IDisposable
{
    private const int SaveStateVersion = 1;
    private const int MaxStateBytes = 16 * 1024 * 1024;
    private static readonly string[] RomFileNames = ["etos192k.img", "etos192.img", "tos104.img"];
    private readonly Lock _sync = new();
    private readonly HashSet<uint> _breakpoints = [];
    private readonly HashSet<byte> _pressedKeys = [];
    private readonly Func<string, string?> _findRom;
    private readonly ILocalizationService _localization;
    private readonly WavStreamRecorder _wavRecorder = new();
    private readonly PrinterHost _printerHost;
    private readonly AtariStSerialPort _serialPort = new();
    private AtariStProfile _profile = AtariStProfile.All[0];
    private AtariStMachine _machine;
    private AtariStDiskImage? _disk;
    private string? _diskPath;
    private string? _diskExtension;
    private bool _diskWritable;
    private MediaFileVersion? _diskVersion;
    private AtariStDiskImage? _floppyB;
    private string? _floppyBPath;
    private string? _floppyBExtension;
    private bool _floppyBWritable;
    private MediaFileVersion? _floppyBVersion;
    private AtariStAcsiDiskImage? _acsiDisk;
    private bool _acsiAutoMounted;
    private string? _acsiPath;
    private bool _acsiWritable;
    private MediaFileVersion? _acsiVersion;
    private long _frameVersion;

    public AtariStEmulatorSession(ILocalizationService localization) : this(localization, FindLocalRom) { }
    internal AtariStEmulatorSession(ILocalizationService localization, Func<string, string?> findRom)
    {
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
        _findRom = findRom ?? throw new ArgumentNullException(nameof(findRom));
        _printerHost = new PrinterHost(PrinterTransport.Centronics, AttachPrinterFromHost);
        _printerHost.Changed += OnPrinterHostChanged;
        _machine = CreateMachine(_profile);
        Profiles = [.. AtariStProfile.All.Select(profile => new EmulatorProfileInfo(profile.Id, localization.GetString(profile.DisplayNameKey)))];
        MediaLocks.Register(this);
    }

    public int FrameWidth => AtariStShifter.Width;
    public int FrameHeight => AtariStShifter.Height;
    public int FramesPerSecond => _profile.IsMono ? 71 : 50;
    public int ClockHz => _profile.CpuClockHz;
    public string CpuArchitecture => "Motorola 68000";
    public uint MaximumDebugAddress => AtariStBus.AddressMask;
    public long TotalCycles { get; private set; }
    public bool BreakpointHit { get; private set; }
    public IReadOnlyList<WpfApp4.Emu.Abstractions.Configuration.Machines.RomFileSpec> SystemRomFiles(string profileId)
    {
        AtariStProfile? profile = AtariStProfile.All.FirstOrDefault(candidate => candidate.Id.Equals(profileId, StringComparison.OrdinalIgnoreCase));
        string[] candidates = profile?.PreferredRomFileNames is { Length: > 0 } preferred ? preferred : RomFileNames;
        return [new("tos", [.. candidates.Select(name => $"atarist/{name}")])];
    }
    public bool SystemRomExists(string path) => LocalRomFiles.ExistsInParents(path);
    public IReadOnlyList<EmulatorProfileInfo> Profiles { get; }
    public string SelectedProfileId => _profile.Id;
    public string? LastError { get; private set; }
    public SerialSocket SerialSocket { get; } = new();
    public event EventHandler? PrinterChanged;
    public PrinterStatus? PrinterStatus
    {
        get
        {
            PrinterHostStatus? status = _printerHost.Status;
            return status is null ? null : new PrinterStatus(status.ProfileId, status.Name, null, status.BytesReceived, status.Overflowed);
        }
    }
    public bool SetPrinter(string? profileId) => _printerHost.SetPrinter(profileId);
    public IReadOnlyList<PrintoutPage> RenderPrintout() => _printerHost.RenderPrintout();
    public byte[] RawPrintout() => _printerHost.RawPrintout();
    public IReadOnlyList<string> SavePrintout(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        return PrintoutExporter.SavePng(RenderPrintout(), filePath);
    }
    public void ClearPrintout() => _printerHost.Clear();
    public bool IsRecordingWav => _wavRecorder.IsRecording;
    public int AudioSampleRate => _machine.Bus.SampleRate;
    public string? MountedDiskPath => _diskPath;
    public string? MountedFloppyBDiskPath => _floppyBPath;
    public string? MountedAcsiDiskPath => _acsiPath;
    public IReadOnlyList<MediaUse> MediaInUse
    {
        get { lock (_sync) { List<MediaUse> media = []; if (_diskPath is not null) media.Add(new("disk-0", _diskPath, _diskWritable)); if (_floppyBPath is not null) media.Add(new("disk-1", _floppyBPath, _floppyBWritable)); if (_acsiPath is not null) media.Add(new("acsi-0", _acsiPath, _acsiWritable)); return media; } }
    }

    private static readonly string[] DefaultAcsiHddFileNames = ["atarist/atarist-hdd.hd", "atarist/atarist.hd", "atarist/atarist-hdd.img", "atarist/atarist.img", "atarist-hdd.hd", "atarist.hd"];

    public bool SelectProfile(string profileId)
    {
        AtariStProfile? profile = AtariStProfile.All.FirstOrDefault(candidate => candidate.Id.Equals(profileId, StringComparison.OrdinalIgnoreCase));
        if (profile is null) return false;
        lock (_sync) { _profile = profile; _machine = CreateMachine(profile); if (_disk is not null) _machine.Dma.Insert(_disk); if (_floppyB is not null) _machine.Dma.Insert(1, _floppyB); if (_acsiDisk is not null) _machine.Dma.InsertAcsi(_acsiDisk); TotalCycles = 0; BreakpointHit = false; _frameVersion++; }
        if (!profile.HasDefaultAcsiHdd && _acsiAutoMounted)
        {
            _ = EjectAcsiDisk();
        }
        else if (profile.HasDefaultAcsiHdd && MountedAcsiDiskPath is null)
        {
            foreach (string name in DefaultAcsiHddFileNames)
            {
                if (_findRom(name) is { } path && File.Exists(path))
                {
                    if (InsertAcsiDisk(path)) _acsiAutoMounted = true;
                    break;
                }
            }
        }
        return true;
    }
    public void PowerCycle() { lock (_sync) { _machine = CreateMachine(_profile); if (_disk is not null) _machine.Dma.Insert(_disk); if (_floppyB is not null) _machine.Dma.Insert(1, _floppyB); if (_acsiDisk is not null) _machine.Dma.InsertAcsi(_acsiDisk); TotalCycles = 0; BreakpointHit = false; _frameVersion++; } }
    public void Reset() { lock (_sync) { _machine.Reset(); TotalCycles = 0; BreakpointHit = false; _frameVersion++; } }

    public bool StepFrame()
    {
        Func<int, JoystickButtons>? perPort = HostGamepadForPort;
        JoystickButtons pad0 = perPort is not null ? perPort(0) : JoystickButtons.None;
        JoystickButtons pad1 = perPort is not null ? perPort(1) : JoystickButtons.None;
        lock (_sync)
        {
            if (perPort is not null)
            {
                _gamepadJoystick[0] = pad0;
                _gamepadJoystick[1] = pad1;
                _machine.Ikbd.SetJoystick(0, _remoteJoystick[0] | pad0);
                _machine.Ikbd.SetJoystick(1, _remoteJoystick[1] | pad1);
            }

            ServeSerialUnsafe();
            BreakpointHit = false;
            long budget = _profile.CpuClockHz / FramesPerSecond;
            long cycles = 0;
            while (cycles < budget)
            {
                long step = _breakpoints.Count == 0 ? _machine.Machine.Run(budget - cycles, CancellationToken.None).CyclesExecuted : _machine.Machine.RunInstruction();
                if (step <= 0) break;
                cycles += step;
                BreakpointHit = _breakpoints.Contains(_machine.Machine.Cpu.ProgramCounter);
                if (BreakpointHit) break;
            }
            TotalCycles += cycles; _frameVersion++;
            return BreakpointHit;
        }
    }
    public void StepInstruction() { lock (_sync) { ServeSerialUnsafe(); TotalCycles += _machine.Machine.RunInstruction(); _frameVersion++; } }
    public bool TypeText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        lock (_sync)
        {
            foreach (char character in text)
            {
                if (!TryMapKey(character, out byte code, out bool shift)) return false;
                if (shift) _machine.Ikbd.SendKey(0x2A, true);
                _machine.Ikbd.SendKey(code, true); _machine.Ikbd.SendKey(code, false);
                if (shift) _machine.Ikbd.SendKey(0x2A, false);
            }
            return true;
        }
    }
    public bool SendKey(byte scanCode, bool pressed)
    {
        if (scanCode == 0 || scanCode >= 0x80) return false;
        lock (_sync)
        {
            if (pressed ? _pressedKeys.Add(scanCode) : _pressedKeys.Remove(scanCode)) _machine.Ikbd.SendKey(scanCode, pressed);
            return true;
        }
    }
    public void ReleaseKeys()
    {
        lock (_sync)
        {
            foreach (byte scanCode in _pressedKeys) _machine.Ikbd.SendKey(scanCode, false);
            _pressedKeys.Clear();
        }
    }
    public string ReadScreenText() => string.Empty;
    public bool TryRender(ref long lastVersion, Span<uint> bgra)
    {
        if (bgra.Length != FrameWidth * FrameHeight) throw new ArgumentException("Atari ST frame must be 640x400.", nameof(bgra));
        lock (_sync) { if (lastVersion == _frameVersion) return false; _machine.CopyFrameTo(bgra); lastVersion = _frameVersion; return true; }
    }
    public int ReadAudioSamples(Span<short> destination)
    {
        AtariStBus source;
        lock (_sync) source = _machine.Bus;
        int read = source.ReadSamples(destination);
        if (read > 0 && _wavRecorder.IsRecording) _wavRecorder.WriteSamples(destination[..read]);
        return read;
    }
    public void StartWavRecording(string filePath) => _wavRecorder.Start(filePath, AudioSampleRate);
    public string? StopWavRecording() => _wavRecorder.Stop();
    public string? FormatRegisters(IReadOnlyList<CpuRegisterSnapshot> registers) =>
        string.Join("  ", registers.Where(register => register.Name is "PC" or "SR").Select(register => $"{register.Name}={register.Value:X8}"));

    public byte[] SaveState()
    {
        lock (_sync)
        {
            byte[]? image = _disk?.Export(_diskExtension ?? ".st");
            byte[]? floppyBImage = _floppyB?.Export(_floppyBExtension ?? ".st");
            byte[]? acsiImage = _acsiDisk?.CopyContents();
            byte[] state = JsonSerializer.SerializeToUtf8Bytes(new AtariStSaveState(SaveStateVersion, _profile.Id, TotalCycles, _machine.Capture(), _diskPath, _diskWritable, _diskExtension, image, _acsiPath, _acsiWritable, acsiImage, _acsiDisk?.Dirty ?? false, _floppyBPath, _floppyBWritable, _floppyBExtension, floppyBImage));
            if (state.Length > MaxStateBytes) throw new InvalidOperationException("Atari ST save state exceeds the 16 MiB limit.");
            return state;
        }
    }
    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length > MaxStateBytes) throw new InvalidDataException("Atari ST save state is too large.");
        AtariStSaveState? state = JsonSerializer.Deserialize<AtariStSaveState>(data);
        AtariStProfile? profile = state is null ? null : AtariStProfile.All.FirstOrDefault(candidate => candidate.Id == state.ProfileId);
        if (state is not { Version: SaveStateVersion, Machine: not null } || profile is null || state.TotalCycles < 0 || (state.DiskPath is null) != (state.DiskContents is null) || (state.AcsiPath is null) != (state.AcsiContents is null) || (state.FloppyBPath is null) != (state.FloppyBContents is null))
            throw new InvalidDataException("Not an Atari ST save state.");
        AtariStMachine machine = CreateMachine(profile); machine.Restore(state.Machine);
        AtariStDiskImage? disk = state.DiskContents is null ? null : AtariStDiskImage.Open(state.DiskContents, state.DiskExtension ?? ".st", state.DiskWritable);
        AtariStDiskImage? floppyB = state.FloppyBContents is null ? null : AtariStDiskImage.Open(state.FloppyBContents, state.FloppyBExtension ?? ".st", state.FloppyBWritable);
        AtariStAcsiDiskImage? acsi = state.AcsiContents is null ? null : AtariStAcsiDiskImage.Parse(state.AcsiContents, state.AcsiWritable);
        acsi?.RestoreDirty(state.AcsiDirty);
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (state.DiskPath is not null) MediaLocks.Claim(this, "disk-0", state.DiskPath, state.DiskWritable);
            if (state.FloppyBPath is not null) MediaLocks.Claim(this, "disk-1", state.FloppyBPath, state.FloppyBWritable);
            if (state.AcsiPath is not null) MediaLocks.Claim(this, "acsi-0", state.AcsiPath, state.AcsiWritable);
            EjectDiskUnsafe();
            EjectFloppyBUnsafe();
            EjectAcsiUnsafe();
            if (state.DiskPath is not null)
            {
                machine.Dma.Insert(disk!);
            }
            if (state.FloppyBPath is not null) machine.Dma.Insert(1, floppyB!);
            if (acsi is not null) machine.Dma.InsertAcsi(acsi);
            _profile = profile; _machine = machine; _disk = disk; _diskPath = state.DiskPath; _diskExtension = state.DiskExtension;
            _diskWritable = state.DiskWritable; _diskVersion = _diskPath is not null && _diskWritable ? MediaFileVersion.Of(_diskPath) : null;
            _floppyB = floppyB; _floppyBPath = state.FloppyBPath; _floppyBExtension = state.FloppyBExtension;
            _floppyBWritable = state.FloppyBWritable; _floppyBVersion = _floppyBPath is not null && _floppyBWritable ? MediaFileVersion.Of(_floppyBPath) : null;
            _acsiDisk = acsi; _acsiPath = state.AcsiPath; _acsiWritable = state.AcsiWritable; _acsiVersion = _acsiPath is not null && _acsiWritable ? (state.AcsiDirty ? MediaFileVersion.Unseen() : MediaFileVersion.Of(_acsiPath)) : null;
            TotalCycles = state.TotalCycles; BreakpointHit = false; _frameVersion++;
        }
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
    public byte[] ReadMemory(uint address, int length) { ArgumentOutOfRangeException.ThrowIfNegative(length); lock (_sync) { byte[] result = new byte[length]; for (int i = 0; i < length; i++) result[i] = _machine.Bus.Read(address + (uint)i); return result; } }
    public string DisassembleAt(uint address, int instructionCount) { lock (_sync) return Disassembler68000.Disassemble(address, instructionCount, a => _machine.Bus.Read(a), _machine.Machine.Cpu.ProgramCounter, _breakpoints); }
    public bool ToggleBreakpoint(uint address) { lock (_sync) { if (_breakpoints.Add(address)) return true; _breakpoints.Remove(address); return false; } }
    public void ClearBreakpoints() { lock (_sync) _breakpoints.Clear(); }
    public IReadOnlyList<uint> GetBreakpoints() { lock (_sync) return [.. _breakpoints.Order()]; }

    private readonly JoystickButtons[] _remoteJoystick = new JoystickButtons[2];
    private readonly JoystickButtons[] _gamepadJoystick = new JoystickButtons[2];
    internal Func<int, JoystickButtons>? HostGamepadForPort { get; set; }

    public void SetJoystick(int port, JoystickButtons buttons)
    {
        if (port is < 0 or > 1) return;
        lock (_sync)
        {
            _remoteJoystick[port] = buttons;
            _machine.Ikbd.SetJoystick(port, buttons | _gamepadJoystick[port]);
        }
    }
    public JoystickButtons GetJoystick(int port) { lock (_sync) return _machine.Ikbd.GetJoystick(port); }
    public bool SetMouse(int deltaX, int deltaY, bool leftButton, bool rightButton = false)
    {
        lock (_sync)
        {
            _machine.Ikbd.MouseButtons(leftButton, rightButton);
            MoveMouseUnsafe(deltaX, deltaY);
            return true;
        }
    }
    /// <summary>
    /// Puts the guest pointer on a pixel of the 640x400 picture with relative motion only: into the bottom-right corner,
    /// where GEM stops it, then back. The bottom right is used because passing the top would open menus.
    /// </summary>
    public void PointMouseAt(double pictureX, double pictureY)
    {
        lock (_sync)
        {
            var scale = PixelsPerMouseCount(_machine.Shifter.Resolution);
            int width = FrameWidth / scale.X, height = FrameHeight / scale.Y;
            MoveMouseUnsafe(width, height);
            MoveMouseUnsafe(Math.Clamp((int)(pictureX / scale.X), 0, width - 1) - (width - 1), Math.Clamp((int)(pictureY / scale.Y), 0, height - 1) - (height - 1));
        }
    }
    // One IKBD packet carries a signed byte per axis.
    private void MoveMouseUnsafe(int deltaX, int deltaY)
    {
        while (deltaX != 0 || deltaY != 0)
        {
            int x = Math.Clamp(deltaX, -127, 127), y = Math.Clamp(deltaY, -127, 127);
            _machine.Ikbd.MouseMove(x, y);
            deltaX -= x; deltaY -= y;
        }
    }
    /// <summary>Pixels of the 640x400 picture per mouse count in the current shifter resolution.</summary>
    public (int X, int Y) MousePixelScale { get { lock (_sync) return PixelsPerMouseCount(_machine.Shifter.Resolution); } }
    internal static (int X, int Y) PixelsPerMouseCount(int resolution) => resolution switch { 0 => (2, 2), 1 => (1, 2), _ => (1, 1) };
    public bool InsertDisk(string path) => InsertFloppySlot(0, path, ref _disk, ref _diskPath, ref _diskExtension, ref _diskWritable, ref _diskVersion);
    public bool EjectDisk() { lock (MediaLocks.Sync) lock (_sync) { try { EjectDiskUnsafe(); LastError = null; return true; } catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { LastError = exception.Message; return false; } } }
    public bool InsertFloppyB(string path) => InsertFloppySlot(1, path, ref _floppyB, ref _floppyBPath, ref _floppyBExtension, ref _floppyBWritable, ref _floppyBVersion);
    public bool EjectFloppyB() { lock (MediaLocks.Sync) lock (_sync) { try { EjectFloppyBUnsafe(); LastError = null; return true; } catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { LastError = exception.Message; return false; } } }
    private bool InsertFloppySlot(int driveIndex, string path, ref AtariStDiskImage? diskSlot, ref string? pathSlot, ref string? extSlot, ref bool writableSlot, ref MediaFileVersion? versionSlot)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            try
            {
                bool writable = !new FileInfo(path).IsReadOnly;
                MediaLocks.Claim(this, $"disk-{driveIndex}", path, writable);
                AtariStDiskImage disk = AtariStDiskImage.Open(path, writable);
                EjectFloppySlotUnsafe(driveIndex, ref diskSlot, ref pathSlot, ref extSlot, ref writableSlot, ref versionSlot);
                _machine.Dma.Insert(driveIndex, disk);
                diskSlot = disk; pathSlot = Path.GetFullPath(path); extSlot = Path.GetExtension(path); writableSlot = writable;
                versionSlot = writable ? MediaFileVersion.Of(path) : null; LastError = null; return true;
            }
            catch (MediaInUseException)
            { LastError = MediaInUseException.MessageKey; return false; }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
            { LastError = exception.Message; return false; }
        }
    }
    public bool InsertAcsiDisk(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        lock (MediaLocks.Sync) lock (_sync)
        {
            try
            {
                bool writable = !new FileInfo(path).IsReadOnly;
                MediaLocks.Claim(this, "acsi-0", path, writable);
                AtariStAcsiDiskImage disk = AtariStAcsiDiskImage.Open(path, writable);
                EjectAcsiUnsafe(); _machine.Dma.InsertAcsi(disk); _acsiDisk = disk; _acsiPath = Path.GetFullPath(path); _acsiWritable = writable;
                _acsiVersion = writable ? MediaFileVersion.Of(path) : null; LastError = null; return true;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or MediaInUseException)
            { LastError = exception.Message; return false; }
        }
    }
    public bool EjectAcsiDisk() { lock (MediaLocks.Sync) lock (_sync) { try { LastError = null; EjectAcsiUnsafe(); return true; } catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { LastError = exception.Message; return false; } } }
    public void Dispose() { SerialSocket.Serve((ISerialMachinePort?)null); _serialPort.Dispose(); _printerHost.Changed -= OnPrinterHostChanged; _printerHost.Dispose(); lock (MediaLocks.Sync) lock (_sync) { try { EjectDiskUnsafe(); EjectFloppyBUnsafe(); EjectAcsiUnsafe(); } finally { MediaLocks.Unregister(this); _wavRecorder.Dispose(); } } }

    private void EjectDiskUnsafe() => EjectFloppySlotUnsafe(0, ref _disk, ref _diskPath, ref _diskExtension, ref _diskWritable, ref _diskVersion);
    private void EjectFloppyBUnsafe() => EjectFloppySlotUnsafe(1, ref _floppyB, ref _floppyBPath, ref _floppyBExtension, ref _floppyBWritable, ref _floppyBVersion);

    private void EjectFloppySlotUnsafe(int driveIndex, ref AtariStDiskImage? diskSlot, ref string? pathSlot, ref string? extSlot, ref bool writableSlot, ref MediaFileVersion? versionSlot)
    {
        if (diskSlot is { Dirty: true, IsWritable: true } && pathSlot is not null && versionSlot is not null)
        {
            string path = versionSlot.PathToWrite(pathSlot); File.WriteAllBytes(path, diskSlot.Export(extSlot ?? ".st")); versionSlot.Wrote(pathSlot, path); versionSlot = MediaFileVersion.Of(path); pathSlot = path; diskSlot.MarkSaved();
        }
        _machine.Dma.Eject(driveIndex); diskSlot = null; pathSlot = null; extSlot = null; writableSlot = false; versionSlot = null;
    }

    private void EjectAcsiUnsafe()
    {
        if (_acsiDisk is { Dirty: true, IsWritable: true } && _acsiPath is not null && _acsiVersion is not null)
        {
            string originalPath = _acsiPath;
            string path = _acsiVersion.PathToWrite(originalPath); File.WriteAllBytes(path, _acsiDisk.CopyContents()); _acsiVersion.Wrote(originalPath, path); _acsiVersion = MediaFileVersion.Of(path); _acsiPath = path; _acsiDisk.MarkSaved();
            if (!string.Equals(originalPath, path, StringComparison.Ordinal)) LastError = $"ACSI media changed externally; data saved to '{path}'.";
        }
        _machine.Dma.EjectAcsi(); _acsiDisk = null; _acsiPath = null; _acsiWritable = false; _acsiVersion = null; _acsiAutoMounted = false;
    }

    private AtariStMachine CreateMachine(AtariStProfile profile)
    {
        byte[] rom = new byte[AtariStProfile.TosRomBytes];
        IEnumerable<string> candidates = profile.PreferredRomFileNames is { Length: > 0 } preferred
            ? preferred.Concat(RomFileNames)
            : RomFileNames;
        foreach (string name in candidates)
        {
            try
            {
                if (_findRom(name) is { } path && File.Exists(path) && AtariStProfile.IsValidRomLength((int)new FileInfo(path).Length))
                {
                    rom = File.ReadAllBytes(path);
                    break;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        AtariStMachine machine = AtariStMachine.Create(profile, rom);
        if (_printerHost.Capture is { } capture) machine.Bus.SetPrinterCapture(capture);
        return machine;
    }
    private void ServeSerialUnsafe()
    {
        if (SerialSocket.Link?.AttachedId is null)
        {
            SerialSocket.Serve((ISerialMachinePort?)null);
            _serialPort.Unbind();
            return;
        }
        _serialPort.Bind(_machine.Mfp, () => _machine.Bus.YmPortA);
        SerialSocket.Serve(_serialPort);
    }
    private void AttachPrinterFromHost(PrinterProfile? profile, PrintCapture? capture)
    {
        _ = profile;
        lock (_sync) _machine.Bus.SetPrinterCapture(capture);
    }
    private void OnPrinterHostChanged() => PrinterChanged?.Invoke(this, EventArgs.Empty);
    public bool HasRom
    {
        get
        {
            IEnumerable<string> candidates = _profile.PreferredRomFileNames is { Length: > 0 } preferred
                ? preferred.Concat(RomFileNames)
                : RomFileNames;
            return candidates.Any(name => _findRom(name) is { } path && File.Exists(path) && AtariStProfile.IsValidRomLength((int)new FileInfo(path).Length));
        }
    }
    private static string? FindLocalRom(string fileName)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null) { string path = Path.Combine(directory.FullName, "roms", "atarist", fileName); if (File.Exists(path)) return path; directory = directory.Parent; }
        return null;
    }
    private static bool TryMapKey(char input, out byte code, out bool shift)
    {
        shift = char.IsUpper(input); char value = char.ToLowerInvariant(input);
        if (value is >= 'a' and <= 'z')
        {
            ReadOnlySpan<byte> codes = [0x1E,0x30,0x2E,0x20,0x12,0x21,0x22,0x23,0x17,0x24,0x25,0x26,0x32,0x31,0x18,0x19,0x10,0x13,0x1F,0x14,0x16,0x2F,0x11,0x2D,0x15,0x2C];
            code = codes[value - 'a']; return true;
        }
        if (value is >= '1' and <= '9') { code = (byte)(0x02 + value - '1'); return true; }
        code = value switch { '0' => 0x0B, ' ' => 0x39, '\r' or '\n' => 0x1C, '\b' => 0x0E, '\t' => 0x0F, _ => 0xFF };
        return code != 0xFF;
    }
}
