using System.IO;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Abstractions.Keyboard;
using WpfApp4.Emu.Machines.CoCo;
using WpfApp4.Services;

namespace WpfApp4.Modules.CoCo.Services;

public sealed record CoCoSaveState(
    int Version,
    string ProfileId,
    long TotalCycles,
    CoCoSnapshot Machine,
    string? CartridgePath,
    byte[]? CartridgeImage,
    string? TapePath = null,
    bool DiskController = false,
    string? Disk0 = null,
    string? Disk1 = null,
    CoCoDiskMediaState? Disk0Media = null,
    CoCoDiskMediaState? Disk1Media = null);

/// <summary>Thread-safe TRS-80 Color Computer / Dragon 32 session used by the raster view and debugger.</summary>
public sealed partial class CoCoEmulatorSession : IRasterMachineSession, IMediaHolder, IWavRecordingSession, IDisposable, IMatrixKeyboard
{
    private const int SaveStateVersion = 1;
    private const int MaxStateBytes = 16 * 1024 * 1024;
    private const int FrameRate = 60;

    private static readonly string[] RegisterNames =
    [
        "A", "B", "D", "X", "Y", "U", "S", "PC", "DP", "CC"
    ];

    private static readonly CpuMonitorDefinition M6809Monitor = new(
        DisplayName: "Motorola 6809",
        Groups:
        [
            new CpuMonitorGroup("Registers",
            [
                new CpuMonitorRegister("A", 8),
                new CpuMonitorRegister("B", 8),
                new CpuMonitorRegister("D", 16),
                new CpuMonitorRegister("X", 16),
                new CpuMonitorRegister("Y", 16),
            ]),
            new CpuMonitorGroup("Pointers",
            [
                new CpuMonitorRegister("U", 16),
                new CpuMonitorRegister("S", 16),
                new CpuMonitorRegister("PC", 16),
                new CpuMonitorRegister("DP", 8),
            ]),
        ],
        Flags:
        [
            new CpuMonitorFlag(7, 'E', "Entire"),
            new CpuMonitorFlag(6, 'F', "FIRQ mask"),
            new CpuMonitorFlag(5, 'H', "Half-carry"),
            new CpuMonitorFlag(4, 'I', "IRQ mask"),
            new CpuMonitorFlag(3, 'N', "Negative"),
            new CpuMonitorFlag(2, 'Z', "Zero"),
            new CpuMonitorFlag(1, 'V', "Overflow"),
            new CpuMonitorFlag(0, 'C', "Carry"),
        ],
        AddressMask: 0xFFFF)
    {
        FlagsRegister = "CC",
    };

    private readonly Lock _sync = new();
    private readonly HashSet<uint> _breakpoints = [];
    private readonly WavStreamRecorder _wavRecorder = new();
    private readonly JoystickButtons[] _remoteButtons = new JoystickButtons[2];
    private readonly JoystickButtons[] _keyboardButtons = new JoystickButtons[2];
    private readonly JoystickButtons[] _gamepadButtons = new JoystickButtons[2];
    private CoCoMachine _machine;
    private readonly SerialSocket _serial = new();
    public SerialSocket SerialSocket => _serial;
    private ISerialMachinePort? SerialPort => (ISerialMachinePort?)_machine.Bus.Rs232Acia
        ?? (ISerialMachinePort?)_machine.Bus.MaplinSerial ?? _machine.Bus.Serial;
    public bool SerialAvailable { get { lock (_sync) return SerialPort is not null; } }
    private string _selectedProfileId = CoCoMachine.CoCoProfile;
    private byte[]? _cartridgeImage;
    private string? _cartridgePath;
    private string? _tapePath;
    private byte[]? _diskRom;
    private byte[]? _rs232Rom;
    private bool _maplinAttached;
    private readonly CoCoDiskImage?[] _disks = new CoCoDiskImage?[2];

    public bool DiskControllerAttached { get { lock (_sync) return _diskRom is not null; } }
    public bool Rs232Attached { get { lock (_sync) return _rs232Rom is not null; } }
    public bool MaplinAttached { get { lock (_sync) return _maplinAttached; } }

    public bool SetMaplinSerial(bool attached)
    {
        lock (_sync)
        {
            if (attached == _maplinAttached) return true;
            if (attached && (_selectedProfileId != CoCoMachine.Dragon32Profile || _diskRom is not null || _cartridgeImage is not null)) return false;
            if (attached) _machine.Bus.AttachMaplinSerial();
            else _machine.Bus.DetachMaplinSerial();
            _maplinAttached = attached;
            _serial.Serve(SerialPort);
            return true;
        }
    }

    public bool SetRs232Pak(bool attached)
    {
        lock (_sync)
        {
            if (attached == (_rs232Rom is not null)) return true;
            if (!attached)
            {
                _machine.Bus.DetachRs232Pak();
                _rs232Rom = null;
                _serial.Serve(_machine.Bus.Serial);
                return true;
            }
            if (_selectedProfileId != CoCoMachine.CoCoProfile || _diskRom is not null || _cartridgeImage is not null)
                return false;
            byte[]? rom = TryLoadLocalRom("rs232.rom");
            if (rom is not { Length: 4096 })
            {
                LastError = "CoCo_Rs232RomRequired";
                return false;
            }
            _machine.Bus.AttachRs232Pak(rom);
            _rs232Rom = rom;
            _serial.Serve(_machine.Bus.Rs232Acia);
            LastError = null;
            return true;
        }
    }
    public string? DiskPath(int drive) { lock (_sync) return drive is >= 0 and < 2 ? _disks[drive]?.FilePath : null; }

    public bool SetDiskController(bool attached)
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (attached == (_diskRom is not null)) return true;
            if (!attached)
            {
                if (!SavePendingDisk(0) || !SavePendingDisk(1)) return false;
                _machine.Bus.DetachDiskController();
                _diskRom = null;
                Array.Clear(_disks);
                return true;
            }
            if (_cartridgeImage is not null || _rs232Rom is not null || _maplinAttached) return false;
            byte[]? rom = _selectedProfileId == CoCoMachine.Dragon32Profile
                ? TryLoadLocalRom("ddos10.rom") ?? TryLoadLocalRom("dragon-dos.rom")
                : TryLoadLocalRom("disk11.rom") ?? TryLoadLocalRom("disk.rom");
            if (rom is not { Length: 8192 })
            {
                LastError = "An 8192-byte local disk controller ROM is required.";
                return false;
            }
            _diskRom = rom;
            _machine.Bus.AttachDiskController(rom);
            LastError = null;
            return true;
        }
    }

    public bool InsertDisk(string path, int drive)
    {
        if (drive is < 0 or > 1 || !IsDiskPath(path)) return false;
        try
        {
            string full = Path.GetFullPath(path);
            lock (MediaLocks.Sync)
            lock (_sync)
            {
                if (_diskRom is null) return false;
                if (!SavePendingDisk(drive)) return false;
                CoCoDiskImage image = new(full);
                MediaLocks.Claim(this, $"drive{drive}", full, image.IsWritable);
                _machine.Bus.InsertDisk(drive, image);
                _disks[drive] = image;
                LastError = null;
                return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException)
        {
            LastError = ex is MediaInUseException ? MediaInUseException.MessageKey : ex.Message;
            return false;
        }
    }

    public bool EjectDisk(int drive)
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (drive is < 0 or > 1 || _disks[drive] is null) return false;
            if (!SavePendingDisk(drive)) return false;
            _machine.Bus.EjectDisk(drive);
            _disks[drive] = null;
            return true;
        }
    }

    public IReadOnlyList<EmulatorDiskDriveStatus> DiskDrives
    {
        get
        {
            lock (_sync)
                return [DiskStatus(0), DiskStatus(1)];
        }
    }

    private EmulatorDiskDriveStatus DiskStatus(int drive) =>
        new(drive, _disks[drive]?.FilePath, _disks[drive]?.IsWritable == true, _disks[drive]?.Dirty == true);

    public bool SaveDisk(int drive)
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (drive is < 0 or > 1 || _disks[drive] is not { IsWritable: true } disk) return false;
            try
            {
                if (disk.Dirty)
                {
                    string destination = disk.SaveDestination();
                    MediaLocks.Claim(this, $"drive{drive}", destination, true);
                    disk.Save(destination);
                }
                LastError = null;
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                LastError = ex is MediaInUseException ? MediaInUseException.MessageKey : ex.Message;
                return false;
            }
        }
    }

    private bool SavePendingDisk(int drive) => _disks[drive]?.Dirty != true || SaveDisk(drive);
    private long _frameVersion;
    private bool _disposed;

    public CoCoEmulatorSession(ILocalizationService? localization = null)
    {
        _printerHost = new(PrinterTransport.Centronics, (_, capture) => _printerCapture = capture);
        _ = _printerHost.SetPrinter("fx80");
        string cocoLabel = localization?.GetString("CoCo_ProfileCoCo") ?? "TRS-80 Color Computer 2";
        string dragonLabel = localization?.GetString("CoCo_ProfileDragon32") ?? "Dragon 32";
        Profiles = [new(CoCoMachine.CoCoProfile, cocoLabel), new(CoCoMachine.Dragon32Profile, dragonLabel)];
        _machine = CreateMachine(_selectedProfileId);
        MediaLocks.Register(this);
    }

    public int FrameWidth { get { lock (_sync) return _machine.FrameSize.Width; } }
    public int FrameHeight { get { lock (_sync) return _machine.FrameSize.Height; } }
    public int FramesPerSecond => FrameRate;
    public int ClockHz => CoCoBus.ClockHz;
    public string CpuArchitecture => "Motorola 6809";
    public uint MaximumDebugAddress => 0xFFFF;
    public CpuMonitorDefinition? MonitorDefinition => M6809Monitor;
    internal Func<JoystickButtons>? HostGamepad { get; set; }
    internal Func<int, JoystickButtons>? HostGamepadForPort { get; set; }
    internal JoystickButtons GetGamepadButtons(int port) => port is 1 or 2 ? _gamepadButtons[port - 1] : JoystickButtons.None;
    public long TotalCycles { get { lock (_sync) return _machine.Machine.TotalCpuCycles; } }
    public bool BreakpointHit { get; private set; }
    public IReadOnlyList<WpfApp4.Emu.Abstractions.Configuration.Machines.RomFileSpec> SystemRomFiles(string profileId) =>
        profileId == CoCoMachine.Dragon32Profile
        ? [new("system", ["coco/d32.rom", "coco/dragon32.rom", "coco/d64rom1.rom", "coco/system.rom"])]
        : [new("system", ["coco/coco2.rom", "coco/coco.rom", "coco/bas13.rom", "coco/bas12.rom", "coco/extbas11.rom", "coco/system.rom"])];
    public IReadOnlyList<EmulatorProfileInfo> Profiles { get; }
    public string SelectedProfileId { get { lock (_sync) return _selectedProfileId; } }
    public bool IsCartridgeInserted { get { lock (_sync) return _cartridgeImage is not null; } }
    public string? CartridgePath { get { lock (_sync) return _cartridgePath; } }
    public string? TapePath { get { lock (_sync) return _tapePath; } }

    public bool LoadTape(string path)
    {
        try
        {
            string fullPath = Path.GetFullPath(path);
            string extension = Path.GetExtension(fullPath).ToLowerInvariant();
            if (extension is not (".cas" or ".wav")) return false;
            byte[] data = File.ReadAllBytes(fullPath);
            lock (MediaLocks.Sync)
            lock (_sync)
            {
                MediaLocks.Claim(this, "tape", fullPath, false);
                bool loaded = extension == ".wav" ? _machine.Bus.Cassette.LoadWave(data) : _machine.Bus.Cassette.Load(data);
                if (!loaded) return false;
                _tapePath = fullPath;
                LastError = null;
                return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            LastError = ex is MediaInUseException ? MediaInUseException.MessageKey : ex.Message;
            return false;
        }
    }

    public bool TapeControl(string action)
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (action.Equals("record", StringComparison.OrdinalIgnoreCase))
            {
                _machine.Bus.TapeRecorder.Start();
                return true;
            }
            if (action.Equals("stop", StringComparison.OrdinalIgnoreCase) && _machine.Bus.TapeRecorder.IsRecording)
            {
                _machine.Bus.TapeRecorder.Stop();
                _ = _machine.Bus.Cassette.Control("stop");
                return true;
            }
            bool result = _machine.Bus.Cassette.Control(action);
            if (result && action.Equals("eject", StringComparison.OrdinalIgnoreCase)) _tapePath = null;
            return result;
        }
    }

    public bool SaveTape(string filePath)
    {
        byte[] wave;
        lock (_sync)
        {
            if (!_machine.Bus.TapeRecorder.HasSignal) return false;
            wave = _machine.Bus.TapeRecorder.ToWave(CoCoBus.ClockHz);
        }
        return TapeWaveFile.Save(filePath, wave);
    }
    public string? LastError { get; private set; }
    public int AudioSampleRate { get { lock (_sync) return _machine.Bus.SampleRate; } }
    public bool IsRecordingWav => _wavRecorder.IsRecording;

    public IReadOnlyList<MediaUse> MediaInUse
    {
        get
        {
            lock (_sync)
            {
                List<MediaUse> media = [];
                if (_cartridgePath is not null) media.Add(new("cartridge", _cartridgePath, false));
                if (_tapePath is not null) media.Add(new("tape", _tapePath, false));
                for (int i = 0; i < _disks.Length; i++)
                    if (_disks[i] is { } disk) media.Add(new($"drive{i}", disk.FilePath, disk.IsWritable));
                return media;
            }
        }
    }

    public bool SelectProfile(string profileId)
    {
        EmulatorProfileInfo? match = Profiles.FirstOrDefault(p => p.Id.Equals(profileId, StringComparison.OrdinalIgnoreCase));
        if (match is null)
        {
            return false;
        }

        lock (_sync)
        {
            if ((_diskRom is not null || _rs232Rom is not null || _maplinAttached) && match.Id != _selectedProfileId) return false;
            _selectedProfileId = match.Id;
            _machine = CreateMachineWithTape(_selectedProfileId, _cartridgeImage);
            ApplyInputsUnsafe();
            _frameVersion++;
            BreakpointHit = false;
        }

        return true;
    }

    public void PowerCycle()
    {
        lock (_sync)
        {
            _machine = CreateMachineWithTape(_selectedProfileId, _cartridgeImage);
            ApplyInputsUnsafe();
            _frameVersion++;
            BreakpointHit = false;
        }
    }

    public void Reset()
    {
        lock (_sync)
        {
            _machine.Reset();
            ApplyInputsUnsafe();
            _frameVersion++;
            BreakpointHit = false;
        }
    }

    public bool StepFrame()
    {
        Func<int, JoystickButtons>? perPort = HostGamepadForPort;
        JoystickButtons pad1 = perPort is not null ? perPort(1) : (HostGamepad?.Invoke() ?? JoystickButtons.None);
        JoystickButtons pad2 = perPort is not null ? perPort(2) : JoystickButtons.None;
        lock (_sync)
        {
            _serial.Serve(SerialPort);
            _gamepadButtons[0] = pad1;
            _gamepadButtons[1] = pad2;
            ApplyInputsUnsafe();
            BreakpointHit = false;

            if (_breakpoints.Count == 0)
            {
                _ = _machine.Machine.Run(CoCoBus.CyclesPerFrame, CancellationToken.None);
            }
            else
            {
                long cycles = 0;
                while (cycles < CoCoBus.CyclesPerFrame)
                {
                    long step = _machine.Machine.RunInstruction();
                    if (step <= 0)
                    {
                        break;
                    }

                    cycles += step;
                    if (_breakpoints.Contains(_machine.Machine.Cpu.ProgramCounter))
                    {
                        BreakpointHit = true;
                        break;
                    }
                }
            }

            _frameVersion++;
            return BreakpointHit;
        }
    }

    public void StepInstruction()
    {
        lock (_sync)
        {
            _serial.Serve(SerialPort);
            _ = _machine.Machine.RunInstruction();
            _frameVersion++;
        }
    }

    public bool TypeText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        lock (_sync)
        {
            return _machine.Bus.EnqueueText(text);
        }
    }

    public string ReadScreenText()
    {
        lock (_sync)
        {
            int cols = _machine.Columns;
            int rows = _machine.Rows;
            ReadOnlySpan<byte> cells = _machine.TextCells;
            if (cols <= 0 || rows <= 0 || cells.Length < cols * rows)
            {
                return string.Empty;
            }

            List<string> lines = new(rows);
            char[] rowChars = new char[cols];
            for (int r = 0; r < rows; r++)
            {
                int rowOffset = r * cols;
                for (int c = 0; c < cols; c++)
                {
                    byte b = cells[rowOffset + c];
                    rowChars[c] = b is >= 0x20 and <= 0x7E ? (char)b : ' ';
                }

                string line = new string(rowChars).TrimEnd();
                if (line.Length > 0)
                {
                    lines.Add(line);
                }
            }

            return string.Join('\n', lines);
        }
    }

    public bool TryRender(ref long lastVersion, Span<uint> bgra)
    {
        lock (_sync)
        {
            (int width, int height) = _machine.FrameSize;
            if (bgra.Length != width * height)
            {
                throw new ArgumentException($"CoCo framebuffer must be {width}x{height}.", nameof(bgra));
            }

            if (lastVersion == _frameVersion)
            {
                return false;
            }

            _ = _machine.CopyFrameTo(bgra);
            lastVersion = _frameVersion;
            return true;
        }
    }

    public byte[] SaveState()
    {
        lock (_sync)
        {
            return JsonSerializer.SerializeToUtf8Bytes(new CoCoSaveState(
                SaveStateVersion,
                _selectedProfileId,
                _machine.Machine.TotalCpuCycles,
                _machine.Capture(),
                _cartridgePath,
                _cartridgeImage is null ? null : (byte[])_cartridgeImage.Clone(),
                _tapePath, _diskRom is not null, _disks[0]?.FilePath, _disks[1]?.FilePath,
                _disks[0]?.Capture(), _disks[1]?.Capture()));
        }
    }

    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length > MaxStateBytes)
        {
            throw new InvalidDataException("CoCo save state is too large.");
        }

        CoCoSaveState? state;
        try
        {
            state = JsonSerializer.Deserialize<CoCoSaveState>(data);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Not a CoCo save state.", ex);
        }

        if (state is not { Version: SaveStateVersion, Machine: not null } || state.TotalCycles < 0
            || !Profiles.Any(p => p.Id == state.ProfileId)
            || (state.CartridgePath is null) != (state.CartridgeImage is null))
        {
            throw new InvalidDataException("Not a CoCo save state.");
        }

        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (state.CartridgePath is not null)
            {
                MediaLocks.Claim(this, "cartridge", state.CartridgePath, false);
            }
            if (state.TapePath is not null) MediaLocks.Claim(this, "tape", state.TapePath, false);
            CoCoDiskImage?[] disks = new CoCoDiskImage?[2];
            CoCoMachine replacement = CreateMachine(state.ProfileId, state.CartridgeImage);
            byte[]? rom = null;
            if (state.DiskController)
            {
                rom = LoadDiskRom(state.ProfileId) ?? throw new InvalidDataException("Disk controller ROM is missing.");
                replacement.Bus.AttachDiskController(rom);
                string?[] paths = [state.Disk0, state.Disk1];
                CoCoDiskMediaState?[] media = [state.Disk0Media, state.Disk1Media];
                PendingDisks pending = new();
                MediaLocks.Register(pending);
                try
                {
                    for (int i = 0; i < paths.Length; i++)
                    {
                        if (paths[i] is not { } path) continue;
                        if (!IsDiskPath(path)) throw new InvalidDataException("Unsupported CoCo disk image.");
                        CoCoDiskImage disk = new(path, media[i], legacyReadOnly: true);
                        string slot = $"drive{i}";
                        MediaLocks.Claim(this, slot, disk.FilePath, disk.IsWritable);
                        pending.Uses.Add(new(slot, disk.FilePath, disk.IsWritable));
                        disks[i] = disk;
                        replacement.Bus.InsertDisk(i, disk);
                    }
                }
                finally
                {
                    MediaLocks.Unregister(pending);
                }
            }
            try { replacement.Restore(state.Machine); }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                throw new InvalidDataException("Invalid CoCo save state.", ex);
            }

            if (!SavePendingDisk(0) || !SavePendingDisk(1))
                throw new IOException(LastError);
            _selectedProfileId = state.ProfileId;
            _machine = replacement;
            _diskRom = rom;
            _rs232Rom = state.Machine.Bus.Rs232Rom;
            _maplinAttached = state.Machine.Bus.Maplin is not null;
            disks.CopyTo(_disks, 0);
            _cartridgePath = state.CartridgePath;
            _tapePath = state.TapePath;
            _cartridgeImage = state.CartridgeImage is null ? null : (byte[])state.CartridgeImage.Clone();
            ApplyInputsUnsafe();
            _frameVersion++;
            BreakpointHit = false;
        }
    }

    private sealed class PendingDisks : IMediaHolder
    {
        public List<MediaUse> Uses { get; } = [];
        public IReadOnlyList<MediaUse> MediaInUse => Uses;
    }

    public IReadOnlyList<CpuRegisterSnapshot> ReadRegisters()
    {
        lock (_sync)
        {
            List<CpuRegisterSnapshot> snapshots = new(RegisterNames.Length);
            foreach (string name in RegisterNames)
            {
                int bits = name is "A" or "B" or "DP" or "CC" ? 8 : 16;
                snapshots.Add(new CpuRegisterSnapshot(name, unchecked((uint)_machine.Cpu.GetRegister(name)), bits));
            }

            return snapshots;
        }
    }

    public byte[] ReadMemory(uint address, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        if (length == 0)
        {
            return [];
        }

        lock (_sync)
        {
            byte[] result = new byte[length];
            for (int i = 0; i < length; i++)
            {
                result[i] = _machine.Bus.Peek(unchecked((ushort)(address + i)));
            }

            return result;
        }
    }

    public string DisassembleAt(uint address, int instructionCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(instructionCount);
        lock (_sync)
        {
            if (instructionCount == 0)
            {
                return string.Empty;
            }

            HashSet<ushort> bps = [.. _breakpoints.Select(static bp => (ushort)bp)];
            return _machine.DisassembleAt((ushort)address, instructionCount, bps);
        }
    }

    public bool ToggleBreakpoint(uint address)
    {
        if (address > 0xFFFF)
        {
            return false;
        }

        lock (_sync)
        {
            if (_breakpoints.Add(address))
            {
                return true;
            }

            _ = _breakpoints.Remove(address);
            return false;
        }
    }

    public void ClearBreakpoints()
    {
        lock (_sync)
        {
            _breakpoints.Clear();
        }
    }

    public IReadOnlyList<uint> GetBreakpoints()
    {
        lock (_sync)
        {
            return [.. _breakpoints.Order()];
        }
    }

    public string? FormatRegisters(IReadOnlyList<CpuRegisterSnapshot> registers) =>
        string.Join("  ", registers
            .Where(x => x.Name is "PC" or "S" or "U" or "X" or "Y" or "D" or "DP" or "CC")
            .Select(x => x.BitWidth > 8 ? $"{x.Name}={x.Value:X4}" : $"{x.Name}={x.Value:X2}"));

    public void SetRemoteButtons(int port, JoystickButtons buttons)
    {
        if (port is not (1 or 2))
        {
            return;
        }

        lock (_sync)
        {
            _remoteButtons[port - 1] = buttons;
            ApplyInputsUnsafe();
        }
    }

    public void SetKeyboardButtons(int port, JoystickButtons buttons)
    {
        if (port is not (1 or 2))
        {
            return;
        }

        lock (_sync)
        {
            _keyboardButtons[port - 1] = buttons;
            ApplyInputsUnsafe();
        }
    }

    public void SetKey(CoCoKey key, bool pressed)
    {
        lock (_sync)
        {
            _machine.Bus.SetKey(key, pressed);
        }
    }

    public void ClearKeys()
    {
        lock (_sync)
        {
            _machine.Bus.ClearKeys();
        }
    }

    public bool SetPcKey(PcKey key, PcKeyModifiers modifiers, bool pressed)
    {
        lock (_sync)
        {
            return _machine.SetPcKey(key, modifiers, pressed);
        }
    }

    public void ReleaseAllKeys()
    {
        lock (_sync)
        {
            _machine.ReleaseAllKeys();
        }
    }

    public bool InsertCartridge(string filePath)
    {
        if (DiskControllerAttached || Rs232Attached || MaplinAttached) return false;
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        try
        {
            string fullPath = Path.GetFullPath(filePath);
            string ext = Path.GetExtension(fullPath);
            if (!ext.Equals(".ccc", StringComparison.OrdinalIgnoreCase)
                && !ext.Equals(".rom", StringComparison.OrdinalIgnoreCase)
                && !ext.Equals(".bin", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("Use a .ccc, .rom, or .bin CoCo / Dragon 32 ROM image.");
            }

            byte[] image = File.ReadAllBytes(fullPath);
            CoCoMachine machine = CreateMachineWithTape(_selectedProfileId, image);

            lock (MediaLocks.Sync)
            lock (_sync)
            {
                MediaLocks.Claim(this, "cartridge", fullPath, false);
                _machine = machine;
                _cartridgeImage = image;
                _cartridgePath = fullPath;
                ApplyInputsUnsafe();
                LastError = null;
                _frameVersion++;
                BreakpointHit = false;
            }

            return true;
        }
        catch (MediaInUseException)
        {
            LastError = MediaInUseException.MessageKey;
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidDataException)
        {
            LastError = ex.Message;
            return false;
        }
    }

    public bool EjectCartridge()
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            _machine = CreateMachineWithTape(_selectedProfileId);
            _cartridgeImage = null;
            _cartridgePath = null;
            ApplyInputsUnsafe();
            LastError = null;
            _frameVersion++;
            BreakpointHit = false;
            return true;
        }
    }

    public void StartWavRecording(string filePath) => _wavRecorder.Start(filePath, AudioSampleRate, 1);

    public string? StopWavRecording() => _wavRecorder.Stop();

    public int ReadAudioSamples(Span<short> samples)
    {
        lock (_sync)
        {
            int read = _machine.Bus.ReadSamples(samples);
            if (read > 0 && _wavRecorder.IsRecording)
            {
                _wavRecorder.WriteSamples(samples[..read]);
            }

            return read;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        lock (MediaLocks.Sync)
        lock (_sync)
        {
            MediaLocks.Unregister(this);
            _disposed = true;
        }

        _printerHost.Dispose();
        _wavRecorder.Dispose();
    }

    private CoCoMachine CreateMachineWithTape(string profileId, byte[]? cartridgeImage = null)
    {
        lock (_sync)
        {
            CoCoCassetteState tape = _machine.Bus.Cassette.Capture();
            CoCoMachine machine = CreateMachine(profileId, cartridgeImage);
            machine.Bus.Cassette.Restore(tape);
            if (_rs232Rom is not null) machine.Bus.AttachRs232Pak(_rs232Rom);
            if (_maplinAttached) machine.Bus.AttachMaplinSerial();
            if (_diskRom is not null)
            {
                machine.Bus.AttachDiskController(_diskRom);
                for (int i = 0; i < _disks.Length; i++)
                    if (_disks[i] is { } disk) machine.Bus.InsertDisk(i, disk);
            }
            return machine;
        }
    }

    private static byte[]? LoadDiskRom(string profileId) => profileId == CoCoMachine.Dragon32Profile
        ? TryLoadLocalRom("ddos10.rom") ?? TryLoadLocalRom("dragon-dos.rom")
        : TryLoadLocalRom("disk11.rom") ?? TryLoadLocalRom("disk.rom");

    private static bool IsDiskPath(string path) =>
        string.Equals(Path.GetExtension(path), ".dsk", StringComparison.OrdinalIgnoreCase)
        || string.Equals(Path.GetExtension(path), ".vdk", StringComparison.OrdinalIgnoreCase);


    private CoCoMachine CreateMachine(string profileId, byte[]? cartridgeImage = null)
    {
        byte[]? systemRom = string.Equals(profileId, CoCoMachine.Dragon32Profile, StringComparison.OrdinalIgnoreCase)
            ? TryLoadLocalRom("d32.rom") ?? TryLoadLocalRom("dragon32.rom") ?? TryLoadLocalRom("d64rom1.rom") ?? TryLoadLocalRom("system.rom")
            : LoadCoCoSystemRom();

        CoCoMachine machine = CoCoMachine.Create(profileId, cartridgeImage, systemRom);
        machine.Bus.PrinterByte = value => _printerCapture?.Add(value);
        return machine;
    }

    private static byte[]? LoadCoCoSystemRom()
    {
        if ((TryLoadLocalRom("coco2.rom") ?? TryLoadLocalRom("coco.rom")) is { } combined)
        {
            return combined;
        }

        byte[]? basic = TryLoadLocalRom("bas13.rom") ?? TryLoadLocalRom("bas12.rom");
        byte[]? extBasic = TryLoadLocalRom("extbas11.rom");
        if (extBasic is { Length: 0x2000 } && basic is { Length: 0x2000 })
        {
            byte[] rom16K = new byte[CoCoBus.SystemRomSize];
            extBasic.CopyTo(rom16K, 0);
            basic.CopyTo(rom16K, 0x2000);
            return rom16K;
        }

        return basic ?? extBasic ?? TryLoadLocalRom("system.rom");
    }

    private static byte[]? TryLoadLocalRom(string fileName)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "roms", "coco", fileName);
        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    private void ApplyInputsUnsafe()
    {
        for (int i = 0; i < 2; i++)
        {
            _machine.Bus.SetJoystick(i + 1, _remoteButtons[i] | _keyboardButtons[i] | _gamepadButtons[i]);
        }
    }
}
