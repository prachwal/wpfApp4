using System.IO;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Lr35902;
using WpfApp4.Emu.Devices.GameBoy;
using WpfApp4.Emu.Machines.GameBoy;
using WpfApp4.Services;

namespace WpfApp4.Modules.GameBoy.Services;

public sealed record GameBoySaveState(int Version, long TotalTCycles, GameBoyMachineSnapshot Machine, string? CartridgePath, byte[]? CartridgeImage, bool IsCgb = false);

/// <summary>Thread-safe DMG/CGB session used by the raster view and debugger.</summary>
public sealed class GameBoyEmulatorSession : IRasterMachineSession, IMediaHolder, IWavRecordingSession, IDisposable
{
    public const string DmgProfileId = "dmg";
    public const string CgbProfileId = "cgb";
    private const int SaveStateVersion = 1;
    private const int MaxStateBytes = 16 * 1024 * 1024;
    private const int Clock = 4_194_304;
    private const int FrameRate = 60;
    private readonly Lock _sync = new();
    private readonly HashSet<uint> _breakpoints = [];
    private readonly ILocalizationService _localization;
    private readonly WavStreamRecorder _wavRecorder = new();
    private GameBoyMachine _machine = new();
    private string _selectedProfileId = DmgProfileId;
    private byte[]? _cartridgeImage;
    private string? _cartridgePath;
    private string? _batteryPath;
    private MediaFileVersion? _batteryVersion;
    private GameBoyButtons _remoteButtons;
    private GameBoyButtons _keyboardButtons;
    private GameBoyButtons _gamepadButtons;
    private long _frameVersion;
    private bool _disposed;

    public GameBoyEmulatorSession(ILocalizationService localization)
    {
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
        Profiles =
        [
            new(DmgProfileId, localization.GetString("GameBoy_ProfileDmg")),
            new(CgbProfileId, localization.GetString("GameBoy_ProfileCgb")),
        ];
        MediaLocks.Register(this);
    }

    public int FrameWidth => GameBoyMachine.Width;
    public int FrameHeight => GameBoyMachine.Height;
    public int FramesPerSecond => FrameRate;
    public int ClockHz { get { lock (_sync) return _machine.Bus.DoubleSpeed ? Clock * 2 : Clock; } }
    public string CpuArchitecture => "Sharp LR35902";
    public uint MaximumDebugAddress => 0xFFFF;
    internal Func<GameBoyButtons>? HostGamepad { get; set; }
    public long TotalCycles { get { lock (_sync) return _machine.TotalTCycles; } }
    public bool BreakpointHit { get; private set; }
    public IReadOnlyList<EmulatorProfileInfo> Profiles { get; }
    public string SelectedProfileId { get { lock (_sync) return _selectedProfileId; } }
    public bool IsCgb { get { lock (_sync) return _selectedProfileId == CgbProfileId; } }
    public bool IsCartridgeInserted { get { lock (_sync) return _cartridgeImage is not null; } }
    public string? CartridgePath { get { lock (_sync) return _cartridgePath; } }
    public string? LastError { get; private set; }
    public bool IsRecordingWav => _wavRecorder.IsRecording;
    public IReadOnlyList<MediaUse> MediaInUse
    {
        get
        {
            lock (_sync)
            {
                if (_cartridgePath is null) return [];
                return _batteryPath is null ? [new("cartridge", _cartridgePath, false)]
                    : [new("cartridge", _cartridgePath, false), new("battery", _batteryPath, true)];
            }
        }
    }

    public bool SelectProfile(string profileId)
    {
        if (string.IsNullOrWhiteSpace(profileId)) return false;
        var normalized = profileId.Equals(DmgProfileId, StringComparison.OrdinalIgnoreCase) ? DmgProfileId
            : profileId.Equals(CgbProfileId, StringComparison.OrdinalIgnoreCase) ? CgbProfileId
            : null;
        if (normalized is null) return false;

        lock (MediaLocks.Sync)
        lock (_sync)
        {
            _ = FlushBatteryUnsafe();
            _selectedProfileId = normalized;
            _machine = CreateMachine(_cartridgeImage, normalized == CgbProfileId, _batteryPath);
            ApplyButtons();
            _frameVersion++;
            BreakpointHit = false;
            return true;
        }
    }

    public void PowerCycle()
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            _ = FlushBatteryUnsafe();
            _machine = CreateMachine(_cartridgeImage, _selectedProfileId == CgbProfileId, _batteryPath);
            ApplyButtons();
            _frameVersion++;
            BreakpointHit = false;
        }
    }
    public void Reset() { lock (_sync) { _machine.Reset(); ApplyButtons(); _frameVersion++; BreakpointHit = false; } }

    public bool StepFrame()
    {
        GameBoyButtons gamepadButtons = HostGamepad?.Invoke() ?? GameBoyButtons.None;
        lock (_sync)
        {
            _gamepadButtons = gamepadButtons;
            ApplyButtons();
            BreakpointHit = false;
            if (_cartridgeImage is null) return false;
            long start = _machine.Bus.FrameNumber;
            long deadline = _machine.TotalTCycles + GameBoyMachine.FrameTCycles * (_machine.Bus.DoubleSpeed ? 2 : 1);
            while (_machine.Bus.FrameNumber == start && _machine.TotalTCycles < deadline)
            {
                _machine.StepInstruction();
                if (_breakpoints.Contains(_machine.Cpu.ProgramCounter)) { BreakpointHit = true; break; }
            }
            _frameVersion++;
            return BreakpointHit;
        }
    }

    public void StepInstruction() { lock (_sync) { _machine.StepInstruction(); _frameVersion++; } }
    public bool TypeText(string text) => false;
    public string ReadScreenText() => string.Empty;
    public bool TryRender(ref long lastVersion, Span<uint> bgra)
    {
        if (bgra.Length != FrameWidth * FrameHeight) throw new ArgumentException("Game Boy framebuffer must be 160x144.", nameof(bgra));
        lock (_sync)
        {
            if (lastVersion == _frameVersion) return false;
            _machine.CopyFrameTo(bgra); lastVersion = _frameVersion; return true;
        }
    }

    public byte[] SaveState()
    {
        lock (_sync)
            return JsonSerializer.SerializeToUtf8Bytes(new GameBoySaveState(SaveStateVersion, _machine.TotalTCycles,
                _machine.Capture(), _cartridgePath, _cartridgeImage is null ? null : (byte[])_cartridgeImage.Clone(),
                _selectedProfileId == CgbProfileId));
    }

    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length > MaxStateBytes) throw new InvalidDataException("Game Boy save state is too large.");
        GameBoySaveState? state;
        try { state = JsonSerializer.Deserialize<GameBoySaveState>(data); }
        catch (JsonException ex) { throw new InvalidDataException("Not a Game Boy save state.", ex); }
        if (state is not { Version: SaveStateVersion, Machine: not null } || state.TotalTCycles < 0
            || (state.CartridgePath is null) != (state.CartridgeImage is null)) throw new InvalidDataException("Not a Game Boy save state.");
        GameBoyMachine replacement;
        try { replacement = new(state.CartridgeImage, isCgb: state.IsCgb); replacement.Restore(state.Machine); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { throw new InvalidDataException("Invalid Game Boy save state.", ex); }
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            string? battery = BatteryFileFor(replacement.Bus.Cartridge, state.CartridgePath);
            if (state.CartridgePath is not null) MediaLocks.Claim(this, "cartridge", state.CartridgePath, false);
            if (battery is not null) MediaLocks.Claim(this, "battery", battery, true);
            _ = FlushBatteryUnsafe();
            _selectedProfileId = state.IsCgb ? CgbProfileId : DmgProfileId;
            _machine = replacement; _cartridgePath = state.CartridgePath; _cartridgeImage = state.CartridgeImage;
            _batteryPath = battery; _batteryVersion = battery is null || !File.Exists(battery) ? MediaFileVersion.Unseen() : MediaFileVersion.Of(battery);
            ApplyButtons(); _frameVersion++; BreakpointHit = false;
        }
    }

    public IReadOnlyList<CpuRegisterSnapshot> ReadRegisters()
    {
        lock (_sync) return [.. _machine.Cpu.Registers.Select(register => new CpuRegisterSnapshot(register.Name, unchecked((uint)register.Value), register.Bits))];
    }
    public byte[] ReadMemory(uint address, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        lock (_sync) { var result = new byte[length]; for (var i = 0; i < length; i++) result[i] = address + (uint)i <= 0xFFFF ? _machine.Bus.Read(address + (uint)i) : (byte)0xFF; return result; }
    }
    public string DisassembleAt(uint address, int instructionCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(instructionCount);
        lock (_sync)
        {
            var lines = new List<string>(instructionCount);
            var pc = (ushort)address;
            for (var i = 0; i < instructionCount && (uint)pc < 0x10000; i++, pc++)
            {
                byte op = _machine.Bus.Read(pc);
                lines.Add($"{pc:X4}: {op:X2}");
            }
            return string.Join(Environment.NewLine, lines);
        }
    }
    public bool ToggleBreakpoint(uint address) { if (address > 0xFFFF) return false; lock (_sync) { if (_breakpoints.Add(address)) return true; _breakpoints.Remove(address); return false; } }
    public void ClearBreakpoints() { lock (_sync) _breakpoints.Clear(); }
    public IReadOnlyList<uint> GetBreakpoints() { lock (_sync) return [.. _breakpoints.Order()]; }
    public string? FormatRegisters(IReadOnlyList<CpuRegisterSnapshot> registers) => string.Join("  ", registers.Where(x => x.Name is "PC" or "SP" or "AF" or "BC" or "DE" or "HL").Select(x => $"{x.Name}={x.Value:X4}"));

    public void SetRemoteButtons(GameBoyButtons buttons)
    {
        lock (_sync) { _remoteButtons = buttons; ApplyButtons(); _frameVersion++; }
    }

    public void SetKeyboardButtons(GameBoyButtons buttons)
    {
        lock (_sync) { _keyboardButtons = buttons; ApplyButtons(); _frameVersion++; }
    }

    public bool InsertCartridge(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return false;
        try
        {
            var fullPath = Path.GetFullPath(filePath);
            if (!Path.GetExtension(fullPath).Equals(".gb", StringComparison.OrdinalIgnoreCase) && !Path.GetExtension(fullPath).Equals(".gbc", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Use a .gb or .gbc ROM image.");
            var image = File.ReadAllBytes(fullPath);
            bool isCgb;
            lock (_sync) isCgb = _selectedProfileId == CgbProfileId;
            var machine = new GameBoyMachine(image, isCgb: isCgb);
            var batteryPath = BatteryFileFor(machine.Bus.Cartridge, fullPath);
            if (batteryPath is not null && File.Exists(batteryPath)) LoadBattery(machine, batteryPath);
            lock (MediaLocks.Sync)
            lock (_sync)
            {
                if (batteryPath is not null) MediaLocks.Claim(this, "battery", batteryPath, true);
                MediaLocks.Claim(this, "cartridge", fullPath, false);
                _ = FlushBatteryUnsafe();
                if (_selectedProfileId == CgbProfileId != isCgb)
                    machine = CreateMachine(image, _selectedProfileId == CgbProfileId, batteryPath);
                _machine = machine; _cartridgeImage = image; _cartridgePath = fullPath; _batteryPath = batteryPath;
                _batteryVersion = batteryPath is null || !File.Exists(batteryPath) ? MediaFileVersion.Unseen() : MediaFileVersion.Of(batteryPath);
                ApplyButtons(); LastError = null; _frameVersion++; BreakpointHit = false;
            }
            return true;
        }
        catch (MediaInUseException) { LastError = MediaInUseException.MessageKey; return false; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { LastError = ex.Message; return false; }
    }
    public bool EjectCartridge()
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (!FlushBatteryUnsafe()) return false;
            _machine = new(isCgb: _selectedProfileId == CgbProfileId); _cartridgeImage = null; _cartridgePath = null; _batteryPath = null; _batteryVersion = null;
            ApplyButtons(); LastError = null; _frameVersion++; return true;
        }
    }
    private static GameBoyMachine CreateMachine(byte[]? cartridgeImage, bool isCgb, string? batteryPath)
    {
        var machine = new GameBoyMachine(cartridgeImage, isCgb: isCgb);
        if (batteryPath is not null && File.Exists(batteryPath)) LoadBattery(machine, batteryPath);
        return machine;
    }

    private static void LoadBattery(GameBoyMachine machine, string path)
    {
        var cartridge = machine.Bus.Cartridge!;
        cartridge.LoadBatteryState(File.ReadAllBytes(path));
        if (!cartridge.HasRtc) return;
        // The cartridge oscillator continues while the emulator is powered off.
        TimeSpan elapsed = DateTime.UtcNow - File.GetLastWriteTimeUtc(path);
        if (elapsed <= TimeSpan.Zero) return;
        long seconds = elapsed.Ticks / TimeSpan.TicksPerSecond;
        long fraction = elapsed.Ticks % TimeSpan.TicksPerSecond;
        cartridge.TickRtc(seconds * Clock + fraction * Clock / TimeSpan.TicksPerSecond);
    }
    public void StartWavRecording(string filePath) => _wavRecorder.Start(filePath, _machine.SampleRate, 2);
    public string? StopWavRecording() => _wavRecorder.Stop();
    public int ReadAudioSamples(Span<short> samples)
    {
        lock (_sync) { var read = _machine.ReadStereoSamples(samples); if (read > 0 && _wavRecorder.IsRecording) _wavRecorder.WriteSamples(samples[..(read * 2)]); return read; }
    }
    private static string? BatteryFileFor(GameBoyCartridge? cartridge, string? romPath) => cartridge?.HasBattery == true && romPath is not null ? Path.ChangeExtension(romPath, ".sav") : null;
    private void ApplyButtons() => _machine.SetButtons(_remoteButtons | _keyboardButtons | _gamepadButtons);

    private bool FlushBatteryUnsafe()
    {
        if (_batteryPath is null || _machine.Bus.Cartridge?.HasBattery != true) return true;
        try
        {
            byte[] data = _machine.Bus.Cartridge.CopyBatteryState();
            string destination = (_batteryVersion ?? MediaFileVersion.Unseen()).PathToWrite(_batteryPath);
            File.WriteAllBytes(destination, data);
            (_batteryVersion ??= MediaFileVersion.Unseen()).Wrote(_batteryPath, destination);
            _batteryPath = destination;
            return true;
        }
        catch (IOException ex) { LastError = ex.Message; return false; }
    }
    public void Dispose()
    {
        if (_disposed) return;
        lock (MediaLocks.Sync) lock (_sync) { _ = FlushBatteryUnsafe(); MediaLocks.Unregister(this); _disposed = true; }
        _wavRecorder.Dispose();
    }
}
