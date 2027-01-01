using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using WpfApp4.Emu.Abstractions.Snapshots;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Devices.Nes;
using WpfApp4.Emu.Machines.Nes;
using WpfApp4.Services;

namespace WpfApp4.Modules.Nes.Services;

[Flags]
internal enum NesButton : byte
{
    None = 0,
    A = 1 << 0,
    B = 1 << 1,
    Select = 1 << 2,
    Start = 1 << 3,
    Up = 1 << 4,
    Down = 1 << 5,
    Left = 1 << 6,
    Right = 1 << 7
}

public sealed class NesEmulatorSession : IRasterMachineSession, IMediaHolder, IWavRecordingSession, IDisposable
{
    private const int SaveStateVersion = 1;
    private const int MaxStateBytes = 8 * 1024 * 1024;
    private const string StateSection = "nes";
    private const string CartridgeSlot = "cartridge";
    private const string BatterySlot = "sram";

    private readonly Lock _sync = new();
    private readonly HashSet<ushort> _breakpoints = [];
    private readonly ILocalizationService _localization;
    private readonly WavStreamRecorder _wavRecorder = new();
    private readonly NesButton[] _remoteButtons = new NesButton[2];
    private NesButton _keyboardButtons;
    private readonly NesButton[] _gamepadButtons = new NesButton[2];
    private NesMachine _machine = NesMachine.Create(NesProfile.All[0], null);
    private byte[]? _cartridgeImage;
    private string? _cartridgeHash;
    private NesBatteryFile? _batteryFile;
    private DateTime? _batteryDirtySince;
    private long _frameVersion;
    private bool _disposed;

    public NesEmulatorSession(ILocalizationService localization)
    {
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
        Profiles = [.. NesProfile.All.Select(profile => new EmulatorProfileInfo(profile.Id, localization.GetString(profile.DisplayNameKey)))];
        MediaLocks.Register(this);
    }

    public int FrameWidth => 256;
    public int FrameHeight => 240;
    public int FramesPerSecond => (int)Math.Round(_machine.Profile.FramesPerSecond);
    public int ClockHz => _machine.Profile.Timing.CpuClockHz;
    public string CpuArchitecture => "Ricoh 2A03/2A07";
    public long TotalCycles { get; private set; }
    public bool BreakpointHit { get; private set; }
    public IReadOnlyList<EmulatorProfileInfo> Profiles { get; }
    public string SelectedProfileId => _machine.Profile.Id;
    public string? CartridgePath { get; private set; }
    public bool IsCartridgeInserted => CartridgePath is not null;
    public string? LastError { get; private set; }
    public string? BatteryConflictPath { get; private set; }
    public int AudioSampleRate => _machine.Audio.SampleRate;
    public bool IsRecordingWav => _wavRecorder.IsRecording;

    public IReadOnlyList<MediaUse> MediaInUse
    {
        get
        {
            lock (_sync)
            {
                if (CartridgePath is not { } path)
                {
                    return [];
                }

                return _batteryFile is null
                    ? [new(CartridgeSlot, path, false)]
                    : [new(CartridgeSlot, path, false), new(BatterySlot, _batteryFile.CurrentPath, true)];
            }
        }
    }

    public bool InsertCartridge(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !Path.GetExtension(filePath).Equals(".nes", StringComparison.OrdinalIgnoreCase))
        {
            LastError = _localization.Format("Nes_CartridgeError", Path.GetFileName(filePath) ?? string.Empty);
            return false;
        }

        string mediaPath = filePath;
        try
        {
            string path = Path.GetFullPath(filePath);
            lock (MediaLocks.Sync)
            lock (_sync)
            {
                MediaLocks.Claim(this, CartridgeSlot, path, false);
                byte[] image = File.ReadAllBytes(path);
                NesMachine replacement = NesMachine.Create(_machine.Profile, image);
                if (!FlushBatteryUnsafe())
                {
                    return false;
                }

                NesBatteryFile? battery = null;
                if (replacement.Bus.Ppu.Mapper.BatteryRam is { } ram)
                {
                    battery = string.Equals(CartridgePath, path, StringComparison.OrdinalIgnoreCase)
                        ? _batteryFile ?? new NesBatteryFile(path)
                        : new NesBatteryFile(path);
                    mediaPath = battery.CurrentPath;
                    MediaLocks.Claim(this, BatterySlot, mediaPath, true);
                    if (battery.TryLoad(ram.Length, out byte[] saved))
                    {
                        saved.CopyTo(ram, 0);
                    }
                }

                _cartridgeHash = Convert.ToHexString(SHA256.HashData(image));
                _cartridgeImage = image;
                CartridgePath = path;
                _batteryFile = battery;
                _batteryDirtySince = null;
                LastError = null;
                ReplaceMachine(replacement);
                return true;
            }
        }
        catch (MediaInUseException)
        {
            LastError = _localization.Format(MediaInUseException.MessageKey, Path.GetFileName(mediaPath));
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException)
        {
            LastError = _localization.Format("Nes_CartridgeError", ex.Message);
            return false;
        }
    }

    public bool EjectCartridge()
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (!FlushBatteryUnsafe())
            {
                return false;
            }

            _cartridgeImage = null;
            _cartridgeHash = null;
            CartridgePath = null;
            _batteryFile = null;
            _batteryDirtySince = null;
            LastError = null;
            ReplaceMachine(NesMachine.Create(_machine.Profile, null));
            return true;
        }
    }

    public bool SelectProfile(string profileId)
    {
        NesProfile? profile = NesProfile.All.FirstOrDefault(candidate => candidate.Id.Equals(profileId, StringComparison.OrdinalIgnoreCase));
        if (profile is null)
        {
            return false;
        }

        lock (MediaLocks.Sync)
        lock (_sync)
        {
            NesMachine replacement = NesMachine.Create(profile, _cartridgeImage);
            if (!FlushBatteryUnsafe())
            {
                return false;
            }

            if (_machine.Bus.Ppu.Mapper.BatteryRam is { } ram && replacement.Bus.Ppu.Mapper.BatteryRam is { } destination)
            {
                ram.CopyTo(destination, 0);
            }

            ReplaceMachine(replacement);
            return true;
        }
    }

    public void PowerCycle()
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            _ = FlushBatteryUnsafe();
            _machine.PowerCycle();
            ResetTimeline();
        }
    }

    public void Reset()
    {
        lock (_sync)
        {
            _machine.Reset();
            ResetTimeline();
        }
    }

    public bool StepFrame()
    {
        Func<int, NesButton>? perPort = HostGamepadForPort;
        NesButton pad1 = perPort is not null ? perPort(1) : (HostGamepad?.Invoke() ?? NesButton.None);
        NesButton pad2 = perPort is not null ? perPort(2) : NesButton.None;
        bool batteryDue;
        bool breakpointHit;
        lock (_sync)
        {
            _gamepadButtons[0] = pad1;
            _gamepadButtons[1] = pad2;
            ApplyButtons();
            long start = _machine.Bus.MasterClock;
            BreakpointHit = false;
            if (_breakpoints.Count == 0)
            {
                _machine.StepFrame();
            }
            else
            {
                long frame = _machine.FrameVersion;
                while (_machine.FrameVersion == frame)
                {
                    if (_machine.Cpu.Step().Cycles == 0)
                    {
                        _machine.StepFrame();
                        break;
                    }

                    if (_breakpoints.Contains((ushort)_machine.Cpu.ProgramCounter))
                    {
                        BreakpointHit = true;
                        break;
                    }
                }
            }

            UpdateAfterStep(start);
            breakpointHit = BreakpointHit;
            batteryDue = _batteryDirtySince is { } dirtySince && NesBatteryFile.IsDueForSave(true, dirtySince, DateTime.UtcNow);
        }

        // Media locks must always be taken before the session lock, so the frame loop lets go first.
        if (batteryDue)
        {
            lock (MediaLocks.Sync)
            lock (_sync)
            {
                if (_batteryDirtySince is { } dirtySince && NesBatteryFile.IsDueForSave(true, dirtySince, DateTime.UtcNow))
                {
                    _ = FlushBatteryUnsafe();
                }
            }
        }

        return breakpointHit;
    }

    internal Func<NesButton>? HostGamepad { get; set; }

    internal Func<int, NesButton>? HostGamepadForPort { get; set; }

    internal NesButton GetGamepadButtons(int port) => port is 1 or 2 ? _gamepadButtons[port - 1] : NesButton.None;

    public void StepInstruction()
    {
        lock (_sync)
        {
            long start = _machine.Bus.MasterClock;
            _ = _machine.Cpu.Step();
            UpdateAfterStep(start);
        }
    }

    private void UpdateAfterStep(long startClock)
    {
        TotalCycles += (_machine.Bus.MasterClock - startClock) / _machine.Profile.Timing.CpuDivisor;
        _frameVersion++;
        if (_batteryFile is not null && _machine.Bus.Ppu.Mapper is { BatteryDirty: true } mapper)
        {
            // Treat the mapper's latch as writes observed since the last frame or single step.
            _batteryDirtySince = DateTime.UtcNow;
            mapper.ClearBatteryDirty();
        }
    }

    public bool TypeText(string text) => false;

    public string ReadScreenText() => string.Empty;

    public bool TryRender(ref long lastVersion, Span<uint> bgra)
    {
        lock (_sync)
        {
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
            byte[] state = JsonSerializer.SerializeToUtf8Bytes(new NesSessionState(SaveStateVersion, _cartridgeHash, TotalCycles, _machine.Capture()));
            return MachineSnapshotFile.Serialize(new(NesModule.ModuleId, MachineSnapshotFile.CurrentVersion,
                new Dictionary<string, byte[]> { [StateSection] = state }));
        }
    }

    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        try
        {
            if (data.Length > MaxStateBytes)
            {
                throw new InvalidDataException(_localization.GetString("Nes_InvalidState"));
            }

            var snapshot = MachineSnapshotFile.Parse(data, NesModule.ModuleId);
            if (!snapshot.Sections.TryGetValue(StateSection, out byte[]? bytes) || JsonSerializer.Deserialize<NesSessionState>(bytes) is not
                { Version: SaveStateVersion, TotalCycles: >= 0, Machine: { Cpu: not null, Devices: not null, Mapper: not null } } state)
            {
                throw new InvalidDataException(_localization.GetString("Nes_InvalidState"));
            }

            lock (_sync)
            {
                NesProfile? profile = NesProfile.All.FirstOrDefault(candidate => candidate.Id == state.Machine.ProfileId);
                if (profile is null || state.CartridgeHash != _cartridgeHash)
                {
                    throw new InvalidDataException(_localization.GetString("Nes_InvalidState"));
                }

                // A failed restore may have changed the replacement. Publish it only after it has loaded.
                NesMachine replacement = NesMachine.Create(profile, _cartridgeImage);
                replacement.Restore(state.Machine);
                if (_machine.Bus.Ppu.Mapper.BatteryRam is { } oldRam && replacement.Bus.Ppu.Mapper.BatteryRam is { } newRam
                    && !oldRam.AsSpan().SequenceEqual(newRam))
                {
                    _batteryDirtySince = DateTime.UtcNow;
                }

                ReplaceMachine(replacement);
                TotalCycles = state.TotalCycles;
            }
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or IOException or InvalidDataException or FormatException or InvalidOperationException)
        {
            throw new InvalidDataException(_localization.GetString("Nes_InvalidState"), ex);
        }
    }

    public IReadOnlyList<CpuRegisterSnapshot> ReadRegisters()
    {
        lock (_sync)
        {
            return [.. _machine.Cpu.Registers.Select(register => new CpuRegisterSnapshot(register.Name, unchecked((uint)register.Value), register.Bits))];
        }
    }

    public byte[] ReadMemory(uint address, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        byte[] bytes = new byte[length];
        lock (_sync)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                ulong current = (ulong)address + (uint)i;
                bytes[i] = current <= ushort.MaxValue ? _machine.Bus.Peek((ushort)current) : (byte)0xFF;
            }
        }

        return bytes;
    }

    public string DisassembleAt(uint address, int instructionCount)
    {
        lock (_sync)
        {
            return Disassembler6502.Disassemble((ushort)address, instructionCount, _machine.Bus.Peek, (ushort)_machine.Cpu.ProgramCounter, _breakpoints);
        }
    }

    public bool ToggleBreakpoint(uint address)
    {
        if (address > ushort.MaxValue)
        {
            return false;
        }

        lock (_sync)
        {
            if (_breakpoints.Add((ushort)address))
            {
                return true;
            }

            _breakpoints.Remove((ushort)address);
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
            return [.. _breakpoints.Order().Select(address => (uint)address)];
        }
    }

    public EmulatorNesPpuState ReadPpuState()
    {
        lock (_sync)
        {
            Ppu2C02 ppu = _machine.Bus.Ppu;
            return new(ppu.Scanline, ppu.Dot, ppu.FrameCount, (ushort)ppu.VramAddress, (ushort)ppu.TempAddress, (byte)ppu.FineX,
                ppu.WriteToggle, ppu.NmiLine, ppu.RenderingEnabled, ppu.OddFrame, ppu.NmiEnabled);
        }
    }

    public byte[] CapturePpuPalette()
    {
        lock (_sync) return _machine.Bus.Ppu.CapturePalette();
    }

    public byte[] CapturePpuOam()
    {
        lock (_sync) return _machine.Bus.Ppu.CaptureOam();
    }

    public byte[] CapturePpuNametables()
    {
        lock (_sync) return _machine.Bus.Ppu.CaptureNametables();
    }

    public byte[] CapturePpuPatterns()
    {
        lock (_sync) return _machine.Bus.Ppu.CapturePatterns();
    }

    public bool SetButtons(int port, IReadOnlyList<string> buttons)
    {
        ArgumentNullException.ThrowIfNull(buttons);
        NesButton mask = 0;
        foreach (string button in buttons)
        {
            NesButton value = button?.ToUpperInvariant() switch
            {
                "A" => NesButton.A,
                "B" => NesButton.B,
                "SELECT" => NesButton.Select,
                "START" => NesButton.Start,
                "UP" => NesButton.Up,
                "DOWN" => NesButton.Down,
                "LEFT" => NesButton.Left,
                "RIGHT" => NesButton.Right,
                _ => 0
            };
            if (value == 0)
            {
                return false;
            }

            mask |= value;
        }

        return SetRemoteButtons(port, mask);
    }

    internal bool SetRemoteButtons(int port, NesButton buttons)
    {
        if (port is < 1 or > 2)
        {
            return false;
        }

        lock (_sync)
        {
            _remoteButtons[port - 1] = buttons;
            ApplyButtons();
            return true;
        }
    }

    internal void SetKeyboardButtons(NesButton buttons)
    {
        lock (_sync)
        {
            _keyboardButtons = buttons;
            ApplyButtons();
        }
    }

    public int ReadAudioSamples(Span<short> samples)
    {
        lock (_sync)
        {
            int count = _machine.Audio.ReadSamples(samples);
            if (count > 0 && _wavRecorder.IsRecording)
            {
                _wavRecorder.WriteSamples(samples[..count]);
            }

            return count;
        }
    }

    public void StartWavRecording(string filePath) => _wavRecorder.Start(filePath, AudioSampleRate);

    public string? StopWavRecording() => _wavRecorder.Stop();

    public bool FlushBattery()
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            return FlushBatteryUnsafe();
        }
    }

    public void Dispose()
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _ = FlushBatteryUnsafe();
            MediaLocks.Unregister(this);
            _wavRecorder.Dispose();
            _disposed = true;
        }
    }

    private void ReplaceMachine(NesMachine replacement)
    {
        _machine = replacement;
        ApplyButtons();
        ResetTimeline();
    }

    private void ResetTimeline()
    {
        _frameVersion++;
        TotalCycles = 0;
        BreakpointHit = false;
    }

    private void ApplyButtons()
    {
        _machine.SetButtons(1, (byte)(_remoteButtons[0] | _keyboardButtons | _gamepadButtons[0]));
        _machine.SetButtons(2, (byte)(_remoteButtons[1] | _gamepadButtons[1]));
    }

    private bool FlushBatteryUnsafe()
    {
        INesMapper mapper = _machine.Bus.Ppu.Mapper;
        if (_batteryFile is null || mapper.BatteryRam is not { } ram || (_batteryDirtySince is null && !mapper.BatteryDirty))
        {
            return true;
        }

        try
        {
            NesBatterySaveResult result = _batteryFile.Save(ram);
            if (result.IsConflict)
            {
                BatteryConflictPath = result.Path;
            }

            mapper.ClearBatteryDirty();
            _batteryDirtySince = null;
            LastError = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _batteryDirtySince = DateTime.UtcNow;
            LastError = _localization.Format("Nes_BatteryError", ex.Message);
            return false;
        }
    }

    private sealed record NesSessionState(int Version, string? CartridgeHash, long TotalCycles, NesMachineSnapshot Machine);
}
