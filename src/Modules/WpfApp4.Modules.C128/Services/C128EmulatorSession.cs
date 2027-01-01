using System.IO;
using System.Text;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Machines.C128;
using WpfApp4.Emu.Machines.Commodore;
using WpfApp4.Services;

namespace WpfApp4.Modules.C128.Services;

public sealed class C128EmulatorSession : IRasterMachineSession, IMediaHolder, IWavRecordingSession, IDisposable
{
    private static readonly uint[] Palette =
    [
        0xFF000000, 0xFFFFFFFF, 0xFF68372B, 0xFF70A4B2, 0xFF6F3D86, 0xFF588D43, 0xFF352879, 0xFFB8C76F,
        0xFF6F4F25, 0xFF433900, 0xFF9A6759, 0xFF444444, 0xFF6C6C6C, 0xFF9AD284, 0xFF6C5EB5, 0xFF959595
    ];
    private readonly Lock _sync = new();
    private readonly WavStreamRecorder _wav = new();
    private readonly HashSet<uint> _breakpoints = [];
    private readonly Func<C128Roms?> _readRoms;
    private readonly Func<string, string, int, byte[]?> _readRom;
    private readonly ILocalizationService? _localization;
    private readonly PrinterHost _printerHost;
    private readonly C128DriveType[] _driveTypes;
    private readonly string?[] _diskPaths = new string?[4];
    private C128Machine? _machine;
    private IecPrinter? _printer;
    private string? _cartridgePath;
    private bool _display80;
    private long _cycles;
    private byte[] _indices = [];
    private readonly JoystickButtons[] _joysticks = new JoystickButtons[2];
    public Func<JoystickButtons>? HostJoystick { get; set; }
    public Func<int, JoystickButtons>? HostJoystickForPort { get; set; }
    public int HostJoystickPort { get; set; } = 2;
    public SerialSocket SerialSocket { get; } = new();
    public string? LastError { get; private set; }

    public event EventHandler? PrinterChanged;

    public C128EmulatorSession(ILocalizationService localization)
        : this(ReadLocalRoms, ReadLocalRom, localization)
    {
        ArgumentNullException.ThrowIfNull(localization);
    }

    internal C128EmulatorSession(
        Func<C128Roms?> readRoms,
        Func<string, string, int, byte[]?>? readRom = null,
        ILocalizationService? localization = null)
    {
        _readRoms = readRoms;
        _readRom = readRom ?? ReadLocalRom;
        _localization = localization;
        _printerHost = new PrinterHost(PrinterTransport.Iec, AttachPrinterFromHost, render: RenderPrinterHost);
        _printerHost.Changed += OnPrinterHostChanged;
        C128DriveType defaultSlot0 = _readRom("c128", "1571.rom", Cbm1571DriveMachine.RomSize) is not null
            ? C128DriveType.Physical1571
            : C128DriveType.Hle1541;
        _driveTypes = [defaultSlot0, C128DriveType.None, C128DriveType.None, C128DriveType.None];
        HasValidRoms = readRoms() is not null;
        MediaLocks.Register(this);
    }

    public bool HasValidRoms { get; private set; }
    public int FrameWidth => Display80 ? 640 : 384;
    public int FrameHeight => Display80 ? 200 : 272;
    public int FramesPerSecond => 50;
    public int ClockHz => C128Machine.ClockHz;
    public const int AudioSampleRate = 44100;
    public bool IsRecordingWav => _wav.IsRecording;
    public void StartWavRecording(string filePath) => _wav.Start(filePath, AudioSampleRate);
    public string? StopWavRecording() => _wav.Stop();
    public int ReadAudioSamples(Span<short> destination)
    {
        lock (_sync)
        {
            if (_machine is null) { destination.Clear(); return 0; }
            int read = _machine.ReadSamples(destination);
            if (read > 0 && _wav.IsRecording) _wav.WriteSamples(destination[..read]);
            return read;
        }
    }
    public string CpuArchitecture { get { lock (_sync) return _machine?.Z80Active != false ? "Zilog Z80" : "MOS 8502"; } }
    public long TotalCycles { get { lock (_sync) return _cycles; } }
    public bool BreakpointHit { get; private set; }
    public IReadOnlyList<WpfApp4.Emu.Abstractions.Configuration.Machines.RomFileSpec> SystemRomFiles(string profileId) =>
        [new("basic", ["c128/basic.rom"]), new("system", ["c128/system.rom"]), new("character", ["c128/chargen.rom"]),
        new("c64Basic", ["c64/c64-basic.bin"]), new("c64Kernal", ["c64/c64-kernal.bin"])];
    public bool SystemRomExists(string path) => LocalRomFiles.ExistsInParents(path, 8);
    public IReadOnlyList<EmulatorProfileInfo> Profiles { get; } = [new("c128", "Commodore 128")];
    public string SelectedProfileId => "c128";
    public bool Display80 { get { lock (_sync) return _machine?.Display80 ?? _display80; } }

    public bool EnsureInitialized()
    {
        lock (_sync)
        {
            if (_machine is not null) return true;
            C128Roms? roms = _readRoms();
            HasValidRoms = roms is not null;
            if (roms is null) return false;
            byte[]? slot0Rom = _driveTypes[0] == C128DriveType.Physical1571
                ? _readRom("c128", "1571.rom", Cbm1571DriveMachine.RomSize)
                : null;
            _machine = new(roms, slot0Rom) { Display80 = _display80 };
            if (_driveTypes[0] != (_machine.Drives[0].DriveType))
            {
                byte[]? rom0 = ResolveDriveRom(_driveTypes[0], out _);
                if (rom0 is not null || _driveTypes[0] is C128DriveType.None or C128DriveType.Hle1541)
                    _machine.ConfigureDrive(0, _driveTypes[0], rom0);
                else
                    _driveTypes[0] = _machine.Drives[0].DriveType;
            }
            for (int i = 1; i < 4; i++)
            {
                if (_driveTypes[i] == C128DriveType.None) continue;
                byte[]? rom = ResolveDriveRom(_driveTypes[i], out _);
                if (rom is not null || _driveTypes[i] == C128DriveType.Hle1541)
                    _machine.ConfigureDrive(i, _driveTypes[i], rom);
                else
                    _driveTypes[i] = C128DriveType.None;
            }
            AttachPrinterUnsafe();
            SerialSocket.Serve(_machine.SerialPort);
            return true;
        }
    }

    public bool SelectProfile(string profileId) => string.Equals(profileId, "c128", StringComparison.OrdinalIgnoreCase) && EnsureInitialized();

    public void PowerCycle()
    {
        lock (_sync)
        {
            if (!EnsureInitialized()) return;
            _machine!.Reset(clearRam: true);
            SerialSocket.Serve(_machine.SerialPort);
            _cycles = 0;
            BreakpointHit = false;
        }
    }

    public void Reset()
    {
        lock (_sync)
        {
            if (!EnsureInitialized()) return;
            _machine!.Reset();
            SerialSocket.Serve(_machine.SerialPort);
            _cycles = 0;
            BreakpointHit = false;
        }
    }

    public void SetDisplay80(bool value)
    {
        lock (_sync)
        {
            _display80 = value;
            if (_machine is not null) _machine.Display80 = value;
        }
    }

    public bool StepFrame()
    {
        lock (_sync)
        {
            BreakpointHit = false;
            if (!EnsureInitialized()) return false;
            JoystickButtons host1;
            JoystickButtons host2;
            Func<int, JoystickButtons>? perPort = HostJoystickForPort;
            if (perPort is not null)
            {
                host1 = perPort(1);
                host2 = perPort(2);
            }
            else
            {
                JoystickButtons host = HostJoystick?.Invoke() ?? JoystickButtons.None;
                host1 = HostJoystickPort == 1 ? host : JoystickButtons.None;
                host2 = HostJoystickPort == 2 ? host : JoystickButtons.None;
            }
            _machine!.SetJoystick(1, _joysticks[0] | host1);
            _machine.SetJoystick(2, _joysticks[1] | host2);
            SerialSocket.Serve(_machine.SerialPort);
            long target = _cycles + 19656;
            while (_cycles < target)
            {
                _cycles += _machine!.Step().Cycles;
                if (_breakpoints.Contains(_machine.ActiveCpu.ProgramCounter)) { BreakpointHit = true; break; }
            }
            return BreakpointHit;
        }
    }

    public bool SetJoystick(int port, JoystickButtons buttons)
    {
        if (port is < 1 or > 2) return false;
        lock (_sync) _joysticks[port - 1] = buttons;
        return true;
    }

    internal JoystickButtons GetJoystick(int port)
    {
        if (port is < 1 or > 2) return JoystickButtons.None;
        lock (_sync) return _machine?.GetJoystick(port) ?? JoystickButtons.None;
    }

    public bool PressExtendedKey(string keyId)
    {
        lock (_sync)
        {
            if (!EnsureInitialized()) return false;
            if (string.Equals(keyId, "CapsLock", StringComparison.OrdinalIgnoreCase))
            { _machine!.Bus.CapsLock = !_machine.Bus.CapsLock; return true; }
            if (!Enum.TryParse(keyId, true, out C128ExtendedKey key) || !Enum.IsDefined(key)) return false;
            _machine!.PressExtendedKey(key);
            return true;
        }
    }

    public void StepInstruction()
    {
        lock (_sync)
        {
            BreakpointHit = false;
            if (EnsureInitialized()) _cycles += _machine!.Step().Cycles;
        }
    }

    public bool TryRender(ref long lastVersion, Span<uint> bgra)
    {
        lock (_sync)
        {
            if (_machine is null) return false;
            var (width, height) = _machine.DisplaySize;
            if (bgra.Length != width * height) return false;
            long version = _machine.FrameVersion * 2 + (_machine.Display80 ? 1 : 0);
            if (version == lastVersion) return false;
            if (_indices.Length != bgra.Length) _indices = new byte[bgra.Length];
            _machine.CopyDisplay(_indices);
            for (int i = 0; i < bgra.Length; i++) bgra[i] = Palette[_indices[i] & 15];
            lastVersion = version;
            return true;
        }
    }

    public bool TypeText(string text)
    {
        lock (_sync) return EnsureInitialized() && _machine!.Keyboard.TryEnqueueText(Encoding.ASCII.GetBytes(text));
    }

    public string ReadScreenText()
    {
        lock (_sync) return _machine?.ReadScreenText() ?? string.Empty;
    }

    public IReadOnlyList<CpuRegisterSnapshot> ReadRegisters()
    {
        lock (_sync) return _machine is null ? [] : [.. _machine.ActiveCpu.Registers.Select(r => new CpuRegisterSnapshot(r.Name, unchecked((uint)r.Value), r.Bits))];
    }

    public byte[] ReadMemory(uint address, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        lock (_sync)
        {
            byte[] result = new byte[length];
            if (_machine is null) return result;
            for (int i = 0; i < length; i++) result[i] = ReadByte((ushort)(address + i));
            return result;
        }
    }

    private byte ReadByte(ushort address) => _machine!.Z80Active ? _machine.Bus.ReadZ80(address) : _machine.Bus.Read8502(address);

    public string DisassembleAt(uint address, int instructionCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(instructionCount);
        lock (_sync)
        {
            if (_machine is null) return string.Empty;
            return _machine.Z80Active
                ? DisassemblerZ80.Disassemble(a => ReadByte((ushort)a), (ushort)address, instructionCount)
                : Disassembler6502.Disassemble((ushort)address, instructionCount, ReadByte, (ushort)_machine.ActiveCpu.ProgramCounter,
                    _breakpoints.Select(b => (ushort)b).ToHashSet());
        }
    }

    public bool ToggleBreakpoint(uint address)
    {
        lock (_sync)
        {
            if (_breakpoints.Add(address & 0xFFFF)) return true;
            _breakpoints.Remove(address & 0xFFFF);
            return false;
        }
    }

    public void ClearBreakpoints() { lock (_sync) { _breakpoints.Clear(); BreakpointHit = false; } }
    public IReadOnlyList<uint> GetBreakpoints() { lock (_sync) return [.. _breakpoints.Order()]; }

    public byte[] SaveState()
    {
        lock (_sync)
        {
            if (!EnsureInitialized()) throw new InvalidOperationException("C128 ROMs are missing.");
            return JsonSerializer.SerializeToUtf8Bytes(_machine!.Capture());
        }
    }

    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length > 4 * 1024 * 1024) throw new InvalidDataException("C128 state is too large.");
        try
        {
            C128MachineState? state = JsonSerializer.Deserialize<C128MachineState>(data);
            lock (_sync)
            {
                if (state is null || !EnsureInitialized()) throw new InvalidDataException("C128 state or ROMs are missing.");
                _machine!.Restore(state);
                SerialSocket.Serve(_machine.SerialPort);
                _cycles = state.Cycles;
                BreakpointHit = false;
            }
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            throw new InvalidDataException("Invalid C128 state.", ex);
        }
    }

    public IReadOnlyList<MediaUse> MediaInUse
    {
        get
        {
            lock (_sync)
            {
                List<MediaUse> media = [];
                for (int i = 0; i < 4; i++)
                {
                    if (_machine?.Drives[i] is { HasDisk: true } slot && (slot.Path ?? _diskPaths[i]) is { } diskPath)
                        media.Add(new($"disk{8 + i}", diskPath, slot.Writable));
                }
                if (_machine?.Cassette.ImagePath is { } tape)
                    media.Add(new("tape", tape, _machine.Cassette.IsWritable));
                if (_cartridgePath is { } cart) media.Add(new("cartridge", cart, false));
                return media;
            }
        }
    }

    public PrinterStatus? PrinterStatus
    {
        get
        {
            PrinterHostStatus? status = _printerHost.Status;
            PrinterProfile? profile = _printerHost.Profile;
            return status is null || profile is null
                ? null
                : new PrinterStatus(status.ProfileId, status.Name, profile.DeviceNumber, status.BytesReceived, status.Overflowed);
        }
    }

    public bool SetPrinter(string? profileId)
    {
        lock (_sync)
        {
            PrinterProfile? profile = profileId is null ? null : PrinterProfiles.Find(profileId);
            if (profileId is not null && (profile is null || !profile.Transports.Contains(PrinterTransport.Iec)))
                return false;
            return _printerHost.SetPrinter(profileId);
        }
    }

    public IReadOnlyList<PrintoutPage> RenderPrintout() => _printerHost.RenderPrintout();
    public byte[] RawPrintout() => _printerHost.RawPrintout();
    public IReadOnlyList<string> SavePrintout(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        return PrintoutExporter.SavePng(RenderPrintout(), filePath);
    }
    public void ClearPrintout() => _printerHost.Clear();

    private void OnPrinterHostChanged() => PrinterChanged?.Invoke(this, EventArgs.Empty);

    private void AttachPrinterFromHost(PrinterProfile? profile, PrintCapture? capture)
    {
        _machine?.AttachPrinter(null);
        _printer = profile is null || capture is null ? null : profile.Create(capture);
        if (_printer is not null) _machine?.AttachPrinter(_printer);
    }

    private void AttachPrinterUnsafe()
    {
        if (_printerHost.Profile is { } profile && _printerHost.Capture is { } capture)
            AttachPrinterFromHost(profile, capture);
    }

    private IReadOnlyList<PrintoutPage> RenderPrinterHost(PrinterProfile profile, PrintCapture capture) =>
        profile.Kind == PrinterKind.Commodore1520 ? _printer?.RenderPages(profile.Paper) ?? [] : capture.RenderPages(profile);

    public C128DriveType GetDriveType(int slotIndex)
    {
        lock (_sync)
        {
            return slotIndex is >= 0 and < 4
                ? (_machine?.Drives[slotIndex].DriveType ?? _driveTypes[slotIndex])
                : C128DriveType.None;
        }
    }

    public bool SetDriveType(int slotIndex, C128DriveType type)
    {
        if (slotIndex is < 0 or >= 4 || !Enum.IsDefined(type)) return false;
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            byte[]? rom = ResolveDriveRom(type, out string? missingRomFile);
            if (missingRomFile is not null)
            {
                LastError = _localization is not null
                    ? _localization.Format("C128_DriveRomMissing", missingRomFile)
                    : $"Drive ROM file '{missingRomFile}' is required for this drive mode.";
                return false;
            }

            if (_machine is not null)
            {
                _machine.ConfigureDrive(slotIndex, type, rom);
            }
            _driveTypes[slotIndex] = type;
            _diskPaths[slotIndex] = null;
            LastError = null;
            return true;
        }
    }

    public string? GetDrivePath(int slotIndex)
    {
        lock (_sync)
        {
            return slotIndex is >= 0 and < 4
                ? (_machine?.Drives[slotIndex].Path ?? _diskPaths[slotIndex])
                : null;
        }
    }

    public bool IsDriveWritable(int slotIndex)
    {
        lock (_sync)
        {
            return slotIndex is >= 0 and < 4 && (_machine?.Drives[slotIndex].Writable ?? false);
        }
    }

    public bool LoadTape(string path)
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            try
            {
                if (!EnsureInitialized()) return false;
                string full = Path.GetFullPath(path);
                if (!File.Exists(full)) return false;
                bool writable = !new FileInfo(full).IsReadOnly;
                MediaLocks.Claim(this, "tape", full, writable);
                _machine!.Cassette.Insert(full, writable);
                return true;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException) { return false; }
        }
    }

    public bool CreateTape(string path)
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            try
            {
                if (!EnsureInitialized()) return false;
                string full = Path.GetFullPath(path);
                if (!string.Equals(Path.GetExtension(full), ".tap", StringComparison.OrdinalIgnoreCase) || File.Exists(full)) return false;
                MediaLocks.Claim(this, "tape", full, writable: true);
                _machine!.Cassette.Insert(full, writable: true);
                return true;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException) { return false; }
        }
    }

    public bool TapeControl(string action)
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (_machine?.Cassette.HasTape != true) return false;
            try
            {
                switch (action.ToUpperInvariant())
                {
                    case "PLAY": _machine.Cassette.Play(); break;
                    case "RECORD": _machine.Cassette.Record(); break;
                    case "STOP": _machine.Cassette.Stop(); break;
                    case "REWIND": _machine.Cassette.Rewind(); break;
                    case "EJECT": _machine.Cassette.Eject(); break;
                    default: return false;
                }
                return true;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException) { return false; }
        }
    }

    public bool IsCartridgeInserted { get { lock (_sync) return _cartridgePath is not null; } }

    public bool InsertCartridge(string path)
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            try
            {
                if (!EnsureInitialized()) return false;
                string full = Path.GetFullPath(path);
                MediaLocks.Claim(this, "cartridge", full, writable: false);
                C128Cartridge cart = C128Cartridge.Parse(File.ReadAllBytes(full));
                _machine!.Bus.Cartridge = cart;
                _cartridgePath = full;
                return true;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException) { return false; }
        }
    }

    public bool EjectCartridge()
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (_cartridgePath is null || _machine is null) return false;
            _machine.Bus.Cartridge = null;
            _cartridgePath = null;
            return true;
        }
    }

    public bool InsertDisk(string path, int slotIndex = 0)
    {
        if (slotIndex is < 0 or >= 4) return false;
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            try
            {
                if (!EnsureInitialized()) return false;
                if (_machine!.Drives[slotIndex].DriveType == C128DriveType.None) return false;
                string full = Path.GetFullPath(path);
                bool writable = !new FileInfo(full).IsReadOnly && !string.Equals(Path.GetExtension(full), ".prg", StringComparison.OrdinalIgnoreCase);
                MediaLocks.Claim(this, $"disk{8 + slotIndex}", full, writable);
                _machine.Drives[slotIndex].Insert(full, writable);
                _diskPaths[slotIndex] = full;
                LastError = null;
                return true;
            }
            catch (MediaInUseException) { LastError = MediaInUseException.MessageKey; return false; }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or UnauthorizedAccessException)
            {
                LastError = ex.Message;
                return false;
            }
        }
    }

    public bool EjectDisk(int slotIndex = 0)
    {
        if (slotIndex is < 0 or >= 4) return false;
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (_machine is null || !_machine.Drives[slotIndex].HasDisk) return false;
            try
            {
                _machine.Drives[slotIndex].Eject();
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                LastError = ex.Message;
                return false;
            }
            _diskPaths[slotIndex] = null;
            LastError = null;
            return true;
        }
    }

    public void Dispose()
    {
        _wav.Dispose();
        SerialSocket.Serve((ISerialMachinePort?)null);
        _printerHost.Dispose();
        lock (MediaLocks.Sync)
        {
            lock (_sync)
            {
                if (_machine is not null)
                {
                    for (int i = 0; i < 4; i++) _machine.Drives[i].Eject();
                    _machine.Cassette.Eject();
                    _machine.Dispose();
                }
            }
            MediaLocks.Unregister(this);
        }
    }

    private byte[]? ResolveDriveRom(C128DriveType type, out string? missingRomFile)
    {
        missingRomFile = null;
        switch (type)
        {
            case C128DriveType.Physical1571:
                if (_readRom("c128", "1571.rom", Cbm1571DriveMachine.RomSize) is { } rom1571)
                    return rom1571;
                missingRomFile = "c128/1571.rom";
                return null;
            case C128DriveType.Physical1541:
                if ((_readRom("c128", "1541.rom", Cbm1541DriveMachine.RomSize)
                    ?? _readRom("c64", "1541.rom", Cbm1541DriveMachine.RomSize)
                    ?? _readRom("commodore-1541", "1541-dos-901229-03.rom", Cbm1541DriveMachine.RomSize)) is { } rom1541)
                    return rom1541;
                missingRomFile = "c128/1541.rom";
                return null;
            default:
                return null;
        }
    }

    private static byte[]? ReadLocalRom(string folder, string file, int size)
    {
        string? dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8 && dir is not null; i++, dir = Directory.GetParent(dir)?.FullName)
        {
            string path = Path.Combine(dir, "roms", folder, file);
            if (!File.Exists(path) || new FileInfo(path).Length != size) continue;
            try { return File.ReadAllBytes(path); }
            catch (IOException) { return null; }
        }
        return null;
    }

    private static C128Roms? ReadLocalRoms()
    {
        byte[]? basic = ReadLocalRom("c128", "basic.rom", 0x8000), system = ReadLocalRom("c128", "system.rom", 0x4000),
            character = ReadLocalRom("c128", "chargen.rom", 0x2000), c64Basic = ReadLocalRom("c64", "c64-basic.bin", 0x2000),
            c64Kernal = ReadLocalRom("c64", "c64-kernal.bin", 0x2000);
        return basic is null || system is null || character is null || c64Basic is null || c64Kernal is null
            ? null : new(basic, system, character, c64Basic, c64Kernal);
    }
}
