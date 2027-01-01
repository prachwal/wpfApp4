using System.IO;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.Cdp1802;
using WpfApp4.Emu.Machines.CosmacVip;
using WpfApp4.Services;

namespace WpfApp4.Modules.CosmacVip.Services;

public sealed record CosmacVipSaveState(
    int Version,
    long TotalCycles,
    CosmacVipSnapshot Machine,
    string? ProgramPath,
    byte[]? ProgramImage);

/// <summary>Thread-safe COSMAC VIP session used by the raster view and debugger.</summary>
public sealed class CosmacVipEmulatorSession : IRasterMachineSession, IMediaHolder, IDisposable
{
    private const int SaveStateVersion = 1;
    private const int MaxStateBytes = 16 * 1024 * 1024;
    private const int FrameRate = 60;

    private readonly Lock _sync = new();
    private readonly HashSet<uint> _breakpoints = [];
    private CosmacVipMachine _machine;
    private byte[]? _programImage;
    private string? _programPath;
    private byte? _manualKeypadKey;
    private byte? _gamepadKeypadKey;
    private long _frameVersion;
    private bool _disposed;

    public CosmacVipEmulatorSession(ILocalizationService localization)
    {
        ArgumentNullException.ThrowIfNull(localization);
        Profiles = [new(CosmacVipMachine.ProfileName, localization.GetString("Nav_CosmacVip"))];
        _machine = CosmacVipMachine.Create();
        MediaLocks.Register(this);
    }

    public int FrameWidth => Cdp1861Pixie.StandardWidth;
    public int FrameHeight => Cdp1861Pixie.StandardHeight;
    public int FramesPerSecond => FrameRate;
    public int ClockHz => CosmacVipMachine.DefaultClockHz;
    public string CpuArchitecture => "RCA CDP1802";
    public uint MaximumDebugAddress => 0xFFFF;
    public CpuMonitorDefinition? MonitorDefinition => Cdp1802Monitor.Instance;
    public bool CanWriteMemory => true;
    public bool CanWriteRegisters => true;
    public long TotalCycles { get { lock (_sync) return _machine.Machine.TotalCpuCycles; } }
    public bool BreakpointHit { get; private set; }
    internal Func<JoystickButtons>? HostGamepad { get; set; }
    internal byte? ActiveKeypadKey { get { lock (_sync) return _manualKeypadKey ?? _gamepadKeypadKey; } }
    public IReadOnlyList<EmulatorProfileInfo> Profiles { get; }
    public string SelectedProfileId => CosmacVipMachine.ProfileName;
    public bool IsCartridgeInserted { get { lock (_sync) return _programImage is not null; } }
    public string? CartridgePath { get { lock (_sync) return _programPath; } }
    public string? LastError { get; private set; }

    public IReadOnlyList<MediaUse> MediaInUse
    {
        get
        {
            lock (_sync)
            {
                return _programPath is null ? [] : [new("cartridge", _programPath, false)];
            }
        }
    }

    public bool SelectProfile(string profileId) =>
        profileId.Equals(CosmacVipMachine.ProfileName, StringComparison.OrdinalIgnoreCase);

    public void PowerCycle()
    {
        lock (_sync)
        {
            _machine = CreateMachine(_programPath, _programImage);
            _frameVersion++;
            BreakpointHit = false;
        }
    }

    public void Reset()
    {
        lock (_sync)
        {
            _machine.Reset();
            if (_programImage is not null)
            {
                ushort loadAddr = GetLoadAddress(_programPath);
                _machine.LoadProgram(loadAddr, _programImage, loadAddr);
            }

            ApplyKeypadUnsafe();
            _machine.SyncPins();
            _frameVersion++;
            BreakpointHit = false;
        }
    }

    public bool StepFrame()
    {
        JoystickButtons gamepad = HostGamepad?.Invoke() ?? JoystickButtons.None;
        lock (_sync)
        {
            _gamepadKeypadKey = MapJoystickToKey(gamepad);
            ApplyKeypadUnsafe();
            _machine.SyncPins();
            BreakpointHit = false;

            if (_breakpoints.Count == 0)
            {
                _ = _machine.Machine.Run(CosmacVipMachine.CyclesPerFrame, CancellationToken.None);
            }
            else
            {
                long cycles = 0;
                while (cycles < CosmacVipMachine.CyclesPerFrame)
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

            _machine.SyncPins();
            _frameVersion++;
            return BreakpointHit;
        }
    }

    public void StepInstruction()
    {
        lock (_sync)
        {
            _machine.SyncPins();
            _ = _machine.Machine.RunInstruction();
            _machine.SyncPins();
            _frameVersion++;
        }
    }

    public bool TypeText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return false;
    }

    public string ReadScreenText() => string.Empty;

    public bool TryRender(ref long lastVersion, Span<uint> bgra)
    {
        if (bgra.Length != FrameWidth * FrameHeight)
        {
            throw new ArgumentException($"COSMAC VIP framebuffer must be {FrameWidth}x{FrameHeight}.", nameof(bgra));
        }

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
            return JsonSerializer.SerializeToUtf8Bytes(new CosmacVipSaveState(
                SaveStateVersion,
                _machine.Machine.TotalCpuCycles,
                _machine.Capture(),
                _programPath,
                _programImage is null ? null : (byte[])_programImage.Clone()));
        }
    }

    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length > MaxStateBytes)
        {
            throw new InvalidDataException("COSMAC VIP save state is too large.");
        }

        CosmacVipSaveState? state;
        try
        {
            state = JsonSerializer.Deserialize<CosmacVipSaveState>(data);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Not a COSMAC VIP save state.", ex);
        }

        if (state is not { Version: SaveStateVersion, Machine: not null } || state.TotalCycles < 0
            || (state.ProgramPath is null) != (state.ProgramImage is null))
        {
            throw new InvalidDataException("Not a COSMAC VIP save state.");
        }

        CosmacVipMachine replacement;
        try
        {
            replacement = CosmacVipMachine.Create();
            replacement.Restore(state.Machine);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new InvalidDataException("Invalid COSMAC VIP save state.", ex);
        }

        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (state.ProgramPath is not null)
            {
                MediaLocks.Claim(this, "cartridge", state.ProgramPath, false);
            }

            _machine = replacement;
            _programPath = state.ProgramPath;
            _programImage = state.ProgramImage is null ? null : (byte[])state.ProgramImage.Clone();
            _frameVersion++;
            BreakpointHit = false;
        }
    }

    public IReadOnlyList<CpuRegisterSnapshot> ReadRegisters()
    {
        lock (_sync)
        {
            IDebuggableCpu cpu = (IDebuggableCpu)_machine.Machine.Cpu;
            return [.. cpu.Registers.Select(static r => new CpuRegisterSnapshot(r.Name, unchecked((uint)r.Value), r.Bits))];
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
                result[i] = _machine.Peek(unchecked((ushort)(address + i)));
            }

            return result;
        }
    }

    public void WriteMemory(uint address, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        lock (_sync)
        {
            for (int i = 0; i < data.Length; i++)
            {
                uint target = address + (uint)i;
                if (target < CosmacVipBus.RamSize)
                {
                    _machine.Bus.Write(target, data[i]);
                }
            }

            _frameVersion++;
        }
    }

    public void SetRegister(string name, long value)
    {
        lock (_sync)
        {
            ((IDebuggableCpu)_machine.Machine.Cpu).SetRegister(name, value);
            _frameVersion++;
        }
    }

    public string DisassembleAt(uint address, int instructionCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(instructionCount);
        lock (_sync)
        {
            return instructionCount == 0 ? string.Empty : _machine.DisassembleAt((ushort)address, instructionCount);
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
            BreakpointHit = false;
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
            .Where(static r => r.Name is "R0" or "D" or "P" or "X" or "DF" or "IE" or "Q")
            .Select(static r => r.BitWidth switch
            {
                16 => $"{r.Name}={r.Value:X4}",
                8 => $"{r.Name}={r.Value:X2}",
                4 => $"{r.Name}={r.Value:X}",
                _ => $"{r.Name}={r.Value}",
            }));

    public void SetKeypadKey(byte? key)
    {
        lock (_sync)
        {
            _manualKeypadKey = key is <= 0x0F ? key : null;
            ApplyKeypadUnsafe();
            _machine.SyncPins();
        }
    }

    private void ApplyKeypadUnsafe()
    {
        byte? active = _manualKeypadKey ?? _gamepadKeypadKey;
        if (active is <= 0x0F)
        {
            _machine.Keypad.SetKeyPressed(active.Value);
        }
        else
        {
            _machine.Keypad.ReleaseKey();
        }
    }

    private static byte? MapJoystickToKey(JoystickButtons buttons)
    {
        if ((buttons & JoystickButtons.Up) != 0) return 0x02;
        if ((buttons & JoystickButtons.Down) != 0) return 0x08;
        if ((buttons & JoystickButtons.Left) != 0) return 0x04;
        if ((buttons & JoystickButtons.Right) != 0) return 0x06;
        if ((buttons & JoystickButtons.Fire) != 0) return 0x05;
        return null;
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
            if (!ext.Equals(".ch8", StringComparison.OrdinalIgnoreCase)
                && !ext.Equals(".bin", StringComparison.OrdinalIgnoreCase)
                && !ext.Equals(".rom", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("Use a .ch8, .bin, or .rom COSMAC VIP program image.");
            }

            byte[] image = File.ReadAllBytes(fullPath);
            CosmacVipMachine machine = CreateMachine(fullPath, image);

            lock (MediaLocks.Sync)
            lock (_sync)
            {
                MediaLocks.Claim(this, "cartridge", fullPath, false);
                _machine = machine;
                _programImage = image;
                _programPath = fullPath;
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
            _machine = CosmacVipMachine.Create();
            _programImage = null;
            _programPath = null;
            LastError = null;
            _frameVersion++;
            BreakpointHit = false;
            return true;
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
    }

    private static CosmacVipMachine CreateMachine(string? programPath, byte[]? programImage)
    {
        CosmacVipMachine machine = CosmacVipMachine.Create();
        if (programImage is not null)
        {
            ushort loadAddr = GetLoadAddress(programPath);
            machine.LoadProgram(loadAddr, programImage, loadAddr);
        }

        return machine;
    }

    private static ushort GetLoadAddress(string? path) =>
        path is not null && path.EndsWith(".ch8", StringComparison.OrdinalIgnoreCase)
            ? (ushort)0x0200
            : (ushort)0x0000;
}
