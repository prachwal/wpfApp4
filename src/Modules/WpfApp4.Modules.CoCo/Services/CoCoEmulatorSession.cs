using System.IO;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;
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
    byte[]? CartridgeImage);

/// <summary>Thread-safe TRS-80 Color Computer / Dragon 32 session used by the raster view and debugger.</summary>
public sealed class CoCoEmulatorSession : IRasterMachineSession, IMediaHolder, IWavRecordingSession, IDisposable, IMatrixKeyboard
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
    private string _selectedProfileId = CoCoMachine.CoCoProfile;
    private byte[]? _cartridgeImage;
    private string? _cartridgePath;
    private long _frameVersion;
    private bool _disposed;

    public CoCoEmulatorSession(ILocalizationService? localization = null)
    {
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
    public long TotalCycles { get { lock (_sync) return _machine.Machine.TotalCpuCycles; } }
    public bool BreakpointHit { get; private set; }
    public IReadOnlyList<EmulatorProfileInfo> Profiles { get; }
    public string SelectedProfileId { get { lock (_sync) return _selectedProfileId; } }
    public bool IsCartridgeInserted { get { lock (_sync) return _cartridgeImage is not null; } }
    public string? CartridgePath { get { lock (_sync) return _cartridgePath; } }
    public string? LastError { get; private set; }
    public int AudioSampleRate { get { lock (_sync) return _machine.Bus.SampleRate; } }
    public bool IsRecordingWav => _wavRecorder.IsRecording;

    public IReadOnlyList<MediaUse> MediaInUse
    {
        get
        {
            lock (_sync)
            {
                return _cartridgePath is null ? [] : [new("cartridge", _cartridgePath, false)];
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
            _machine = CreateMachine(_selectedProfileId, _cartridgeImage);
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
            _machine = CreateMachine(_selectedProfileId, _cartridgeImage);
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
        JoystickButtons gamepad = HostGamepad?.Invoke() ?? JoystickButtons.None;
        lock (_sync)
        {
            _gamepadButtons[0] = gamepad;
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
                _cartridgeImage is null ? null : (byte[])_cartridgeImage.Clone()));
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

        CoCoMachine replacement;
        try
        {
            replacement = CreateMachine(state.ProfileId, state.CartridgeImage);
            replacement.Restore(state.Machine);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new InvalidDataException("Invalid CoCo save state.", ex);
        }

        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (state.CartridgePath is not null)
            {
                MediaLocks.Claim(this, "cartridge", state.CartridgePath, false);
            }

            _selectedProfileId = state.ProfileId;
            _machine = replacement;
            _cartridgePath = state.CartridgePath;
            _cartridgeImage = state.CartridgeImage is null ? null : (byte[])state.CartridgeImage.Clone();
            ApplyInputsUnsafe();
            _frameVersion++;
            BreakpointHit = false;
        }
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
            CoCoMachine machine = CreateMachine(_selectedProfileId, image);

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
            _machine = CreateMachine(_selectedProfileId);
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

        _wavRecorder.Dispose();
    }

    private static CoCoMachine CreateMachine(string profileId, byte[]? cartridgeImage = null)
    {
        byte[]? systemRom = string.Equals(profileId, CoCoMachine.Dragon32Profile, StringComparison.OrdinalIgnoreCase)
            ? TryLoadLocalRom("d32.rom") ?? TryLoadLocalRom("dragon32.rom") ?? TryLoadLocalRom("d64rom1.rom") ?? TryLoadLocalRom("system.rom")
            : LoadCoCoSystemRom();

        return CoCoMachine.Create(profileId, cartridgeImage, systemRom);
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
