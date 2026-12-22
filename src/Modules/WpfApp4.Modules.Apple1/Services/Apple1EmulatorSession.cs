using WpfApp4.Emu.Abstractions.Configuration.Machines;
using System.IO;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Devices.Cassette;
using WpfApp4.Emu.Machines.Apple1;
using WpfApp4.RasterDisplay.Glyphs;
using WpfApp4.Services;

namespace WpfApp4.Modules.Apple1.Services;

/// <summary>Contents of a <c>.a1state</c> file. The tape in the recorder is not part of it.</summary>
public sealed record Apple1SaveState(
    int Version, string ProfileId, long TotalCycles, CpuSnapshot Cpu, byte[] LowRam, byte[] HighRam,
    ApplePiaTerminalState Terminal, byte[] PendingInput);

/// <summary>What the cassette recorder is doing.</summary>
public sealed record Apple1TapeStatus(string? Name, CassetteMode Mode, TimeSpan Position, TimeSpan Length, bool IsWritable);

/// <summary>
/// Thread-safe host of the Apple I: ROM loading from the ignored <c>roms/apple1</c> folder, 60 Hz stepping, pasted
/// input, the 40x24 picture, the cassette recorder, debugger access and save states.
/// </summary>
public sealed class Apple1EmulatorSession : IRasterMachineSession, IDisposable, IMediaHolder
{
    public const int FramesPerSecond = 60;
    public const int MaxPendingInput = 64 * 1024;
    public const string WozRomFile = "apple1-woz.rom";
    public const string BasicRomFile = "apple1-integer-basic.rom";
    public const string PromRomFile = "apple1-aci.rom";
    public const string KrusaderRomFile = "apple1-krusader.rom";
    public const string CharacterRomFile = "apple1-2513.bin";
    private const int SaveStateVersion = 1;
    private const int InputSliceCycles = 256;
    private const long MaxStateFileBytes = 1024 * 1024;
    private const long MaxTapeFileBytes = 256L * 1024 * 1024;
    private const uint Background = 0xFF000000;
    private const uint Foreground = 0xFFE8EEE8;

    private readonly Lock _sync = new();
    private readonly Func<string, string?> _findRom;
    private readonly HashSet<ushort> _breakpoints = [];
    private readonly Queue<byte> _pendingInput = new();
    private readonly Apple1CassetteInterface _cassette = new();
    private readonly RasterGlyphFont _font;
    private Apple1Machine _machine;
    private long _version;

    public Apple1EmulatorSession()
        : this(FindLocalRom)
    {
    }

    public Apple1EmulatorSession(IConfiguration configuration)
        : this(ConfiguredRomPaths.CreateFinder(configuration, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [WozRomFile] = "Apple1MonitorRomPath", [BasicRomFile] = "Apple1BasicRomPath",
            [PromRomFile] = "Apple1AciRomPath", [KrusaderRomFile] = "Apple1KrusaderRomPath"
        }, FindLocalRom, "apple1"))
    {
        if (Enum.TryParse(configuration["Emulation:Apple1Firmware"], true, out Apple1FirmwareKind firmware)
            && Apple1Profile.All.FirstOrDefault(profile => profile.Firmware == firmware) is { } profile)
            _ = SelectProfile(profile.Id);
    }

    /// <param name="findRom">Maps a ROM file name to its path, or null when the user does not have it.</param>
    public Apple1EmulatorSession(Func<string, string?> findRom)
    {
        MediaLocks.Register(this); // asked about media only, which is empty until one is inserted
        ArgumentNullException.ThrowIfNull(findRom);
        _findRom = findRom;
        byte[]? characters = ReadRom(CharacterRomFile, Apple1CharacterRom.Length);
        HasCharacterRom = characters is not null;
        _font = characters is null ? BuiltInRetroFont.Instance : Apple1CharacterRom.Parse(characters);

        Apple1Profile profile = TryLoadRoms(Apple1Profile.All[0], out Apple1Roms? roms)
            ? Apple1Profile.All[0]
            : Apple1Profile.All.Single(p => p.Firmware == Apple1FirmwareKind.MiniMonitor);
        roms ??= new Apple1Roms(Apple1MiniMonitor.CreateRom(), CassetteProm: ReadRom(PromRomFile, Apple1Machine.PromLength));
        SelectedProfile = profile;
        _machine = Apple1Machine.Create(roms, _cassette);
        HasCassetteProm = roms.CassetteProm is not null;
    }

    public Apple1Profile SelectedProfile { get; private set; }

    /// <summary>RAM at $0000. Changing it power cycles the machine.</summary>
    public int RamKb { get; private set; } = Apple1Machine.DefaultRamKb;

    /// <summary>False when the built-in retro font stands in for the Signetics 2513.</summary>
    public bool HasCharacterRom { get; }

    /// <summary>True when the ACI PROM is mapped at $C100, so <c>C100R</c> works.</summary>
    public bool HasCassetteProm { get; private set; }

    public int FrameWidth => ApplePiaTerminal.Columns * _font.GlyphWidth;

    public int FrameHeight => ApplePiaTerminal.Rows * _font.GlyphHeight;

    int IRasterMachineSession.FramesPerSecond => FramesPerSecond;

    public int ClockHz => Apple1Machine.ClockHz;

    public long TotalCycles { get; private set; }

    public bool BreakpointHit { get; private set; }

    public string SelectedProfileId => SelectedProfile.Id;

    public IReadOnlyList<EmulatorProfileInfo> Profiles { get; } =
        [.. Apple1Profile.All.Select(p => new EmulatorProfileInfo(p.Id, p.DisplayName))];

    public int PendingInputCount
    {
        get
        {
            lock (_sync)
            {
                return _pendingInput.Count;
            }
        }
    }

    /// <summary>ROM files a profile needs that are missing or have the wrong size.</summary>
    public IReadOnlyList<string> MissingRoms(string profileId)
    {
        if (Apple1Profile.FindById(profileId) is not { } profile)
        {
            return [];
        }

        List<string> missing = [];
        if (profile.Firmware is Apple1FirmwareKind.Woz or Apple1FirmwareKind.WozBasic
            && ReadRom(WozRomFile, Apple1Machine.MonitorLength) is null)
        {
            missing.Add(WozRomFile);
        }

        if (profile.Firmware == Apple1FirmwareKind.WozBasic && ReadRom(BasicRomFile, Apple1Machine.BasicLength) is null)
        {
            missing.Add(BasicRomFile);
        }

        if (profile.Firmware == Apple1FirmwareKind.Krusader && ReadRom(KrusaderRomFile, Apple1Machine.LargeMonitorLength) is null)
        {
            missing.Add(KrusaderRomFile);
        }

        return missing;
    }

    public bool SelectProfile(string profileId)
    {
        if (Apple1Profile.FindById(profileId) is not { } profile || !TryLoadRoms(profile, out Apple1Roms? roms))
        {
            return false;
        }

        lock (_sync)
        {
            ReplaceUnsafe(profile, roms!);
        }

        return true;
    }

    /// <summary>Fits another amount of RAM and power cycles. False when the size or the current ROMs are unavailable.</summary>
    public bool SetRamKb(int ramKb)
    {
        if (!Apple1Machine.RamSizesKb.Contains(ramKb) || !TryLoadRoms(SelectedProfile, out Apple1Roms? roms))
        {
            return false;
        }

        lock (_sync)
        {
            RamKb = ramKb;
            ReplaceUnsafe(SelectedProfile, roms!);
        }

        return true;
    }

    public bool Configure(string profileId, int ramKb)
    {
        if (!Apple1Machine.RamSizesKb.Contains(ramKb) || Apple1Profile.FindById(profileId) is not { } profile
            || !TryLoadRoms(profile, out Apple1Roms? roms)) return false;
        lock (_sync)
        {
            if (SelectedProfile == profile && RamKb == ramKb) return true;
            RamKb = ramKb;
            ReplaceUnsafe(profile, roms!);
        }
        return true;
    }

    public void PowerCycle()
    {
        lock (_sync)
        {
            // The ROM files may have disappeared since the profile was chosen; the running images stay usable then.
            if (TryLoadRoms(SelectedProfile, out Apple1Roms? roms))
            {
                ReplaceUnsafe(SelectedProfile, roms!);
            }
            else
            {
                Reset();
            }
        }
    }

    /// <summary>The RESET key: RAM and the screen survive; a running paste is dropped.</summary>
    public void Reset()
    {
        lock (_sync)
        {
            _pendingInput.Clear();
            _machine.Reset();
            BreakpointHit = false;
            _version++;
        }
    }

    public bool StepFrame()
    {
        lock (_sync)
        {
            BreakpointHit = false;
            long budget = ClockHz / FramesPerSecond;
            long executed = 0;
            while (executed < budget && !BreakpointHit)
            {
                FeedInputUnsafe();
                long cycles = _breakpoints.Count > 0
                    ? _machine.Machine.RunInstruction()
                    : _machine.Machine.Run(Math.Min(InputSliceCycles, budget - executed), CancellationToken.None).CyclesExecuted;
                if (cycles <= 0)
                {
                    break;
                }

                executed += cycles;
                BreakpointHit = _breakpoints.Contains((ushort)_machine.Machine.Cpu.ProgramCounter);
            }

            TotalCycles += executed;
            _version++;
            return BreakpointHit;
        }
    }

    public void StepInstruction()
    {
        lock (_sync)
        {
            BreakpointHit = false;
            FeedInputUnsafe();
            TotalCycles += _machine.Machine.RunInstruction();
            _version++;
        }
    }

    /// <summary>
    /// Types or pastes text: printable ASCII, Return, backspace and Escape. A form feed presses CLEAR SCREEN.
    /// A text that does not fit in the paste buffer is refused as a whole, so a listing is never cut short.
    /// </summary>
    public bool TypeText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string keys = new([.. text
            .Replace("\r\n", "\r", StringComparison.Ordinal)
            .Replace('\n', '\r')
            .Where(c => c is >= ' ' and <= '~' or '\r' or '\b' or '\u001B' or '\f')]);
        lock (_sync)
        {
            if (keys.Length == 0 || _pendingInput.Count + keys.Length > MaxPendingInput)
            {
                return false;
            }

            foreach (char key in keys)
            {
                if (key == '\f')
                {
                    _machine.Terminal.ClearScreen();
                    _version++;
                }
                else
                {
                    _pendingInput.Enqueue((byte)key);
                }
            }

            return true;
        }
    }

    public void CancelPaste()
    {
        lock (_sync)
        {
            _pendingInput.Clear();
        }
    }

    public string ReadScreenText()
    {
        lock (_sync)
        {
            return _machine.Terminal.ReadText();
        }
    }

    public bool TryRender(ref long lastVersion, Span<uint> bgra)
    {
        if (bgra.Length != FrameWidth * FrameHeight)
        {
            throw new ArgumentException("The buffer must hold one frame.", nameof(bgra));
        }

        Span<byte> cells = stackalloc byte[ApplePiaTerminal.Columns * ApplePiaTerminal.Rows];
        lock (_sync)
        {
            if (lastVersion == _version)
            {
                return false;
            }

            lastVersion = _version;
            _machine.Terminal.CopyTextCellsTo(cells);
        }

        Render(cells, bgra);
        return true;
    }

    /// <summary>Puts a WAV tape into the recorder. With <paramref name="writable"/> a missing file is created.</summary>
    /// <exception cref="IOException">The file cannot be used; also thrown as other I/O related exceptions.</exception>
    public void InsertTape(string path, bool writable)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!string.Equals(Path.GetExtension(path), ".wav", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Apple I tapes are WAV files.");
        }

        if (File.Exists(path) && new FileInfo(path).Length > MaxTapeFileBytes)
        {
            throw new InvalidDataException("The tape file is too large.");
        }

        lock (MediaLocks.Sync)
        lock (_sync)
        {
            MediaLocks.Claim(this, "tape", path, writable);
            _cassette.Insert(path, writable);
        }
    }

    IReadOnlyList<MediaUse> IMediaHolder.MediaInUse
    {
        get
        {
            lock (_sync)
            {
                return _cassette.Deck.ImagePath is { } tape ? [new MediaUse("tape", tape, _cassette.Deck.IsWritable)] : [];
            }
        }
    }

    public void Dispose() => MediaLocks.Unregister(this);

    /// <summary>play, record, stop, rewind or eject. False when there is no tape or the action is unknown.</summary>
    /// <exception cref="InvalidOperationException">Recording on a protected or foreign-format tape.</exception>
    public bool ControlTape(string action)
    {
        lock (_sync)
        {
            if (!_cassette.Deck.HasTape)
            {
                return false;
            }

            switch (action?.ToUpperInvariant())
            {
                case "PLAY":
                    _cassette.Play();
                    return true;
                case "RECORD":
                    _cassette.Record();
                    return _cassette.Deck.Mode == CassetteMode.Recording;
                case "STOP":
                    _cassette.Stop();
                    return true;
                case "REWIND":
                    _cassette.Rewind();
                    return true;
                case "EJECT":
                    _cassette.Eject();
                    return true;
                default:
                    return false;
            }
        }
    }

    public Apple1TapeStatus ReadTapeStatus()
    {
        lock (_sync)
        {
            CassetteDeck deck = _cassette.Deck;
            return new Apple1TapeStatus(deck.ImageName, deck.Mode, deck.Position, deck.Length, deck.IsWritable);
        }
    }

    public IReadOnlyList<CpuRegisterSnapshot> ReadRegisters()
    {
        lock (_sync)
        {
            IDebuggableCpu cpu = (IDebuggableCpu)_machine.Machine.Cpu;
            return
            [
                new("PC", (uint)cpu.GetRegister("PC"), 16),
                new("A", (uint)cpu.GetRegister("A"), 8),
                new("X", (uint)cpu.GetRegister("X"), 8),
                new("Y", (uint)cpu.GetRegister("Y"), 8),
                new("SP", (uint)cpu.GetRegister("SP"), 8),
                new("P", (uint)cpu.GetRegister("P"), 8),
            ];
        }
    }

    public byte[] ReadMemory(uint address, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        lock (_sync)
        {
            byte[] data = new byte[length];
            for (int i = 0; i < length; i++)
            {
                data[i] = _machine.Peek(unchecked((ushort)(address + i)));
            }

            return data;
        }
    }

    public string DisassembleAt(uint address, int instructionCount)
    {
        lock (_sync)
        {
            return Disassembler6502.Disassemble(
                (ushort)address, instructionCount, _machine.Peek, (ushort)_machine.Machine.Cpu.ProgramCounter, _breakpoints);
        }
    }

    public bool ToggleBreakpoint(uint address)
    {
        lock (_sync)
        {
            if (_breakpoints.Add((ushort)address))
            {
                return true;
            }

            _ = _breakpoints.Remove((ushort)address);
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
            return [.. _breakpoints.Order().Select(static address => (uint)address)];
        }
    }

    public byte[] SaveState()
    {
        lock (_sync)
        {
            return JsonSerializer.SerializeToUtf8Bytes(new Apple1SaveState(
                SaveStateVersion, SelectedProfile.Id, TotalCycles, _machine.Machine.Cpu.Capture(),
                ReadRamUnsafe(0, _machine.LowRamLength), ReadRamUnsafe(Apple1Machine.HighRamStart, Apple1Machine.RamBankLength),
                _machine.Terminal.CaptureState(), [.. _pendingInput]));
        }
    }

    /// <summary>Restores a state. The running machine is replaced only after the whole file was accepted.</summary>
    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length > MaxStateFileBytes)
        {
            throw new InvalidDataException("The save state file is too large.");
        }

        try
        {
            Apple1SaveState? state = JsonSerializer.Deserialize<Apple1SaveState>(data);
            if (state is not { Version: SaveStateVersion, Cpu: not null, Terminal: not null }
                || state.LowRam is null
                || !Apple1Machine.RamSizesKb.Any(kb => kb * 1024 == state.LowRam.Length)
                || state.HighRam is not { Length: Apple1Machine.RamBankLength }
                || state.PendingInput is not { Length: <= MaxPendingInput }
                || state.TotalCycles < 0
                || Apple1Profile.FindById(state.ProfileId) is not { } profile
                || !TryLoadRoms(profile, out Apple1Roms? roms))
            {
                throw new InvalidDataException("Not a usable Apple I save state.");
            }

            lock (_sync)
            {
                int ramKb = state.LowRam.Length / 1024;
                Apple1Machine machine = Apple1Machine.Create(roms!, _cassette, ramKb: ramKb);
                for (int i = 0; i < state.LowRam.Length; i++)
                {
                    machine.Machine.Bus.Write((uint)i, state.LowRam[i]);
                }

                for (int i = 0; i < state.HighRam.Length; i++)
                {
                    machine.Machine.Bus.Write((uint)(Apple1Machine.HighRamStart + i), state.HighRam[i]);
                }

                machine.Terminal.RestoreState(state.Terminal);
                machine.Machine.Cpu.Restore(state.Cpu);

                _machine = machine;
                RamKb = ramKb;
                SelectedProfile = profile;
                HasCassetteProm = roms!.CassetteProm is not null;
                _pendingInput.Clear();
                foreach (byte value in state.PendingInput)
                {
                    _pendingInput.Enqueue(value);
                }

                TotalCycles = state.TotalCycles;
                BreakpointHit = false;
                _version++;
            }
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            throw new InvalidDataException("Not a usable Apple I save state.", ex);
        }
    }

    /// <summary>Looks for <c>roms/apple1/&lt;file&gt;</c> in the application folder and its parents.</summary>
    private static string? FindLocalRom(string fileName)
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, "roms", "apple1", fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private byte[]? ReadRom(string fileName, int length)
    {
        try
        {
            return _findRom(fileName) is { } path && new FileInfo(path).Length == length ? File.ReadAllBytes(path) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private bool TryLoadRoms(Apple1Profile profile, out Apple1Roms? roms)
    {
        var configuration = Apple1Configurations.For(profile, RamKb);
        var romSet = Apple1Configurations.RomSetFor(configuration);
        string FileFor(string role) => Path.GetFileName(romSet.Files.Single(file => file.Role == role).Paths[0]);
        byte[]? monitor = profile.Firmware switch
        {
            Apple1FirmwareKind.MiniMonitor => Apple1MiniMonitor.CreateRom(),
            Apple1FirmwareKind.Krusader => ReadRom(FileFor("monitor"), Apple1Machine.LargeMonitorLength),
            _ => ReadRom(FileFor("monitor"), Apple1Machine.MonitorLength),
        };
        byte[]? basic = profile.Firmware == Apple1FirmwareKind.WozBasic ? ReadRom(FileFor("basic"), Apple1Machine.BasicLength) : null;
        roms = monitor is null || (profile.Firmware == Apple1FirmwareKind.WozBasic && basic is null)
            ? null
            : new Apple1Roms(monitor, basic, ReadRom(PromRomFile, Apple1Machine.PromLength));
        return roms is not null;
    }

    private void ReplaceUnsafe(Apple1Profile profile, Apple1Roms roms)
    {
        // Pulling the plug ends a recording; what was recorded goes to the file.
        try
        {
            _cassette.Stop();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The file cannot be written right now. The recorder keeps the recording, so Stop can be retried.
        }

        var configuration = Apple1Configurations.For(profile, RamKb);
        _machine = Apple1Machine.Create(roms, _cassette, ramKb: (int)configuration.NumberParameter(MachineConfiguration.RamParameter)!.Value);
        SelectedProfile = profile;
        HasCassetteProm = roms.CassetteProm is not null;
        _pendingInput.Clear();
        TotalCycles = 0;
        BreakpointHit = false;
        _version++;
    }

    private byte[] ReadRamUnsafe(int start, int length)
    {
        byte[] ram = new byte[length];
        for (int i = 0; i < ram.Length; i++)
        {
            ram[i] = _machine.Machine.Bus.Read((uint)(start + i));
        }

        return ram;
    }

    // The terminal presents the next key only after the program read the previous one, so nothing is lost.
    private void FeedInputUnsafe()
    {
        while (_pendingInput.TryPeek(out byte value) && _machine.Terminal.CanAcceptInput)
        {
            _ = _machine.Terminal.TryEnqueueInput(value);
            _ = _pendingInput.Dequeue();
        }
    }

    private void Render(ReadOnlySpan<byte> cells, Span<uint> bgra)
    {
        int width = FrameWidth;
        for (int row = 0; row < ApplePiaTerminal.Rows; row++)
        {
            for (int column = 0; column < ApplePiaTerminal.Columns; column++)
            {
                ReadOnlySpan<byte> glyph = _font.GetGlyphRows(cells[(row * ApplePiaTerminal.Columns) + column]);
                for (int y = 0; y < _font.GlyphHeight; y++)
                {
                    int offset = (((row * _font.GlyphHeight) + y) * width) + (column * _font.GlyphWidth);
                    for (int x = 0; x < _font.GlyphWidth; x++)
                    {
                        bgra[offset + x] = (glyph[y] & (0x80 >> x)) != 0 ? Foreground : Background;
                    }
                }
            }
        }
    }
}
