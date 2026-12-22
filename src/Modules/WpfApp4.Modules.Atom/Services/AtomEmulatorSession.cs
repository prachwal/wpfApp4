using System.IO;
using System.Text.Json;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Abstractions.Keyboard;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Machines.Atom;
using WpfApp4.Services;

namespace WpfApp4.Modules.Atom.Services;

public sealed record AtomSaveState(
    int Version,
    string ProfileId,
    long TotalCycles,
    AtomSnapshot Machine,
    string? CartridgePath,
    byte[]? CartridgeImage,
    string? TapePath = null,
    AtomDiskMediaState? Disk = null);

/// <summary>Thread-safe Acorn Atom session used by the raster view and debugger.</summary>
public sealed partial class AtomEmulatorSession : IRasterMachineSession, IMediaHolder, IWavRecordingSession, IDisposable, IMatrixKeyboard
{
    private const int SaveStateVersion = 1;
    private const int MaxStateBytes = 16 * 1024 * 1024;
    private const int FrameRate = 60;

    private readonly Lock _sync = new();
    private readonly HashSet<uint> _breakpoints = [];
    private readonly WavStreamRecorder _wavRecorder = new();

    private AtomMachine _machine;
    private string _selectedProfileId = AtomMachine.AtomProfile;
    private byte[]? _cartridgeImage;
    private string? _cartridgePath;
    private string? _tapePath;
    public string? TapePath { get { lock (_sync) return _tapePath; } }
    private long _frameVersion;
    private bool _disposed;

    public AtomEmulatorSession(ILocalizationService? localization = null)
    {
        string atomLabel = localization?.GetString("Atom_ProfileAtom") ?? "Acorn Atom (32KB RAM)";
        string atom2kLabel = localization?.GetString("Atom_ProfileAtom2k") ?? "Acorn Atom (2KB Base RAM)";
        Profiles =
        [
            new(AtomMachine.AtomProfile, atomLabel),
            new(AtomMachine.Atom2kProfile, atom2kLabel)
        ];
        _machine = CreateMachine(_selectedProfileId);
        _printerHost = new(PrinterTransport.Centronics, AttachPrinter);
        _printerHost.Changed += OnPrinterChanged;
        MediaLocks.Register(this);
    }

    public int FrameWidth { get { lock (_sync) return _machine.FrameSize.Width; } }
    public int FrameHeight { get { lock (_sync) return _machine.FrameSize.Height; } }
    public int FramesPerSecond => FrameRate;
    public int ClockHz => AtomBus.ClockHz;
    public string CpuArchitecture => "MOS 6502";
    public uint MaximumDebugAddress => 0xFFFF;
    public CpuMonitorDefinition? MonitorDefinition => Mos6502Monitor.Instance;
    public long TotalCycles { get { lock (_sync) return _machine.Machine.TotalCpuCycles; } }
    public bool BreakpointHit { get; private set; }
    public IReadOnlyList<WpfApp4.Emu.Abstractions.Configuration.Machines.RomFileSpec> SystemRomFiles(string profileId) =>
        [new("utility", ["atom/utility.rom"]), new("basic", ["atom/basic.rom"])];
    public IReadOnlyList<EmulatorProfileInfo> Profiles { get; }
    public string SelectedProfileId { get { lock (_sync) return _selectedProfileId; } }
    public bool IsCartridgeInserted { get { lock (_sync) return _cartridgeImage is not null; } }
    public string? CartridgePath { get { lock (_sync) return _cartridgePath; } }
    public string? LastError { get; private set; }
    public int AudioSampleRate { get { lock (_sync) return _machine.SampleRate; } }
    public bool IsRecordingWav => _wavRecorder.IsRecording;

    public IReadOnlyList<MediaUse> MediaInUse
    {
        get
        {
            lock (_sync)
            {
                List<MediaUse> uses = [];
                if (_cartridgePath is not null) uses.Add(new("cartridge", _cartridgePath, false));
                if (_tapePath is not null) uses.Add(new("tape", _tapePath, false));
                if (_disk is { } disk) uses.Add(new("drive0", disk.Path, disk.Image.IsWritable));
                return uses;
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
            _selectedProfileId = match.Id;
            ReplaceMachine(CreateMachine(_selectedProfileId, _cartridgeImage));
            _frameVersion++;
            BreakpointHit = false;
        }

        return true;
    }

    public void PowerCycle()
    {
        lock (_sync)
        {
            ReplaceMachine(CreateMachine(_selectedProfileId, _cartridgeImage));
            _frameVersion++;
            BreakpointHit = false;
        }
    }

    public void Reset()
    {
        lock (_sync)
        {
            _machine.Reset();
            _frameVersion++;
            BreakpointHit = false;
        }
    }

    public bool StepFrame()
    {
        lock (_sync)
        {
            BreakpointHit = false;

            if (_breakpoints.Count == 0)
            {
                _ = _machine.Machine.Run(AtomBus.CyclesPerFrame, CancellationToken.None);
            }
            else
            {
                long cycles = 0;
                while (cycles < AtomBus.CyclesPerFrame)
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
            _ = _machine.Machine.RunInstruction();
            _frameVersion++;
        }
    }

    public bool TypeText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return false;
    }

    public string ReadScreenText() => string.Empty;

    public void SetKey(string keyName, bool pressed)
    {
        lock (_sync)
        {
            _machine.SetKey(keyName, pressed);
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

    public bool TryRender(ref long lastVersion, Span<uint> bgra)
    {
        lock (_sync)
        {
            (int width, int height) = _machine.FrameSize;
            if (bgra.Length != width * height)
            {
                throw new ArgumentException($"Atom framebuffer must be {width}x{height}.", nameof(bgra));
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
            return JsonSerializer.SerializeToUtf8Bytes(new AtomSaveState(
                SaveStateVersion,
                _selectedProfileId,
                _machine.Machine.TotalCpuCycles,
                _machine.Capture(),
                _cartridgePath,
                _cartridgeImage is null ? null : (byte[])_cartridgeImage.Clone(), _tapePath, CaptureDisk()));
        }
    }

    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length > MaxStateBytes)
        {
            throw new InvalidDataException("Atom save state is too large.");
        }

        AtomSaveState? state;
        try
        {
            state = JsonSerializer.Deserialize<AtomSaveState>(data);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Not an Atom save state.", ex);
        }

        if (state is not { Version: SaveStateVersion, Machine: not null } || state.TotalCycles < 0
            || !Profiles.Any(p => p.Id == state.ProfileId)
            || (state.CartridgePath is null) != (state.CartridgeImage is null))
        {
            throw new InvalidDataException("Not an Atom save state.");
        }

        AtomMachine replacement;
        try
        {
            replacement = CreateMachine(state.ProfileId, state.CartridgeImage);
            replacement.Restore(state.Machine);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new InvalidDataException("Invalid Atom save state.", ex);
        }

        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (state.CartridgePath is not null)
            {
                MediaLocks.Claim(this, "cartridge", state.CartridgePath, false);
            }
            if (state.TapePath is not null) MediaLocks.Claim(this, "tape", state.TapePath, false);

            _selectedProfileId = state.ProfileId;
            _machine = replacement;
            RestoreDisk(state.Disk);
            AttachPrinter(null, _printerHost.Capture);
            _cartridgePath = state.CartridgePath;
            _tapePath = state.TapePath;
            _cartridgeImage = state.CartridgeImage is null ? null : (byte[])state.CartridgeImage.Clone();
            _frameVersion++;
            BreakpointHit = false;
        }
    }

    public IReadOnlyList<CpuRegisterSnapshot> ReadRegisters()
    {
        lock (_sync)
        {
            var regs = _machine.Cpu.Registers;
            List<CpuRegisterSnapshot> list = new(regs.Count);
            foreach (var r in regs)
            {
                list.Add(new CpuRegisterSnapshot(r.Name, (uint)r.Value, r.Bits));
            }

            return list;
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
            byte[] buffer = new byte[length];
            for (int i = 0; i < length; i++)
            {
                buffer[i] = _machine.Bus.Peek(unchecked((ushort)(address + i)));
            }

            return buffer;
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
            return Disassembler6502.Disassemble(
                (ushort)address,
                instructionCount,
                _machine.Bus.Peek,
                (ushort)_machine.Machine.Cpu.ProgramCounter,
                bps);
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

    public bool InsertCartridge(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        try
        {
            string fullPath = Path.GetFullPath(filePath);
            string ext = Path.GetExtension(fullPath);
            if (!ext.Equals(".rom", StringComparison.OrdinalIgnoreCase)
                && !ext.Equals(".bin", StringComparison.OrdinalIgnoreCase)
                && !ext.Equals(".atm", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("Use a .rom, .bin, or .atm Acorn Atom image.");
            }

            byte[] image = File.ReadAllBytes(fullPath);
            AtomMachine machine = CreateMachine(_selectedProfileId, image);

            lock (MediaLocks.Sync)
            lock (_sync)
            {
                MediaLocks.Claim(this, "cartridge", fullPath, false);
                ReplaceMachine(machine);
                _cartridgeImage = image;
                _cartridgePath = fullPath;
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
            ReplaceMachine(CreateMachine(_selectedProfileId));
            _cartridgeImage = null;
            _cartridgePath = null;
            LastError = null;
            _frameVersion++;
            BreakpointHit = false;
            return true;
        }
    }

    public bool LoadTape(string path)
    {
        try
        {
            string fullPath = Path.GetFullPath(path);
            string extension = Path.GetExtension(fullPath).ToLowerInvariant();
            if (extension is not (".tap" or ".atm" or ".wav" or ".uef")) return false;
            byte[] data = File.ReadAllBytes(fullPath);
            lock (MediaLocks.Sync)
            lock (_sync)
            {
                MediaLocks.Claim(this, "tape", fullPath, false);
                _machine.Bus.Cassette.Load(data, extension == ".wav", extension == ".uef");
                _tapePath = fullPath;
                LastError = null;
            }
            return true;
        }
        catch (MediaInUseException) { LastError = MediaInUseException.MessageKey; return false; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        { LastError = ex.Message; return false; }
    }

    public bool TapeControl(string action)
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (action.Equals("record", StringComparison.OrdinalIgnoreCase))
            {
                _machine.Bus.Cassette.Stop();
                _machine.Bus.TapeRecorder.Start();
                return true;
            }
            if (action.Equals("stop", StringComparison.OrdinalIgnoreCase) && _machine.Bus.TapeRecorder.IsRecording)
            {
                _machine.Bus.TapeRecorder.Stop();
                return true;
            }
            if (_tapePath is null) return false;
            switch (action.ToLowerInvariant())
            {
                case "play": _machine.Bus.Cassette.Play(); break;
                case "stop": _machine.Bus.Cassette.Stop(); break;
                case "rewind": _machine.Bus.Cassette.Rewind(); break;
                case "eject": _machine.Bus.Cassette.Rewind(); _tapePath = null; break;
                default: return false;
            }
            return true;
        }
    }

    public bool SaveTape(string filePath)
    {
        lock (_sync)
        {
            var recorder = _machine.Bus.TapeRecorder;
            return recorder.HasSignal && !recorder.IsRecording && TapeWaveFile.Save(filePath, recorder.ToWave(AtomBus.ClockHz));
        }
    }

    public void StartWavRecording(string filePath) => _wavRecorder.Start(filePath, AudioSampleRate, 1);
    public string? StopWavRecording() => _wavRecorder.Stop();

    private void ReplaceMachine(AtomMachine machine)
    {
        machine.Bus.TapeRecorder.Restore(_machine.Bus.TapeRecorder.Capture());
        if (_tapePath is not null) machine.Bus.Cassette.Restore(_machine.Bus.Cassette.Capture());
        _machine = machine;
        if (_disk is { } disk) _machine.Bus.Fdc?.Insert(0, disk.Image);
        AttachPrinter(null, _printerHost.Capture);
    }

    private static AtomMachine CreateMachine(string profile, byte[]? program = null)
    {
        AtomMachine machine = AtomMachine.Create(
            profile: profile,
            utilityRom: TryLoadLocalRom("utility.rom"),
            basicRom: TryLoadLocalRom("basic.rom"),
            program: program);
        if (TryLoadLocalRom("dos.rom") is { } dos) machine.Bus.AttachDiskController(dos);
        return machine;
    }

    private static byte[]? TryLoadLocalRom(string fileName)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "roms", "atom", fileName);
        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    public int ReadAudioSamples(Span<short> samples)
    {
        lock (_sync)
        {
            int read = _machine.ReadSamples(samples);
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

        _wavRecorder.Dispose();
        _printerHost.Changed -= OnPrinterChanged;
        _printerHost.Dispose();
    }
}
