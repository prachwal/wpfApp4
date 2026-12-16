using System.IO;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Devices.Cassette;
using WpfApp4.Emu.Machines.Apple2;
using WpfApp4.RasterDisplay.Glyphs;
using WpfApp4.Services;

namespace WpfApp4.Modules.Apple2.Services;

internal sealed record Apple2SaveState(int Version, long TotalCycles, CpuSnapshot Cpu, Apple2BusState Bus);
public sealed record Apple2TapeStatus(string? Path, string? Name, CassetteMode Mode, TimeSpan Position, TimeSpan Length, bool Writable);

public sealed class Apple2EmulatorSession : IRasterMachineSession, IMediaHolder, IDisposable
{
    public const int Columns = 40;
    public const int Rows = 24;
    public const int FramesPerSecond = 60;
    private const int SaveStateVersion = 1;
    private const int InputSliceCycles = 256;
    private const int MaxPendingInput = 4096;
    private const long MaxTapeFileBytes = 256L * 1024 * 1024;
    public const string RomFolder = "apple2";
    public const string RomFileName = "apple2.rom";
    public const string CharacterRomFileName = "character.rom";
    private const uint Foreground = 0xFFE8E3D2;
    private const uint Background = 0xFF17191C;
    private readonly Lock _sync = new();
    private readonly Queue<byte> _pendingInput = new();
    private readonly HashSet<ushort> _breakpoints = [];
    private readonly Apple2CassetteInterface _cassette = new();
    private readonly byte[] _rom = LoadRom();
    private readonly RasterGlyphFont _font = LoadCharacterFont();
    private Apple2Machine _machine;
    private long _version;

    public Apple2EmulatorSession()
    {
        MediaLocks.Register(this);
        _machine = Apple2Machine.Create(_rom, cassette: _cassette);
    }

    public int ClockHz => Apple2Machine.ClockHz;
    public int FrameWidth => Columns * _font.GlyphWidth;
    public int FrameHeight => Rows * _font.GlyphHeight;
    public long TotalCycles { get; private set; }
    public bool BreakpointHit { get; private set; }
    public string SelectedProfileId => "apple2-48k";
    public IReadOnlyList<EmulatorProfileInfo> Profiles { get; } = [new("apple2-48k", "Apple II · 48 KiB")];
    int IRasterMachineSession.FrameWidth => FrameWidth;
    int IRasterMachineSession.FrameHeight => FrameHeight;
    int IRasterMachineSession.FramesPerSecond => FramesPerSecond;
    public bool HasLanguageCard { get { lock (_sync) return _machine.Bus.Expansions.GetCard(0) is Apple2LanguageCard; } }

    public void SetPaddle(int index, byte value) { lock (_sync) _machine.Bus.SetPaddle(index, value); }
    public void SetGameButton(int index, bool pressed) { lock (_sync) _machine.Bus.SetButton(index, pressed); }

    public bool SetLanguageCard(bool attached)
    {
        lock (_sync)
        {
            bool current = _machine.Bus.Expansions.GetCard(0) is Apple2LanguageCard;
            if (current == attached) return false;
            if (attached) _machine.Bus.Expansions.Insert(0, new Apple2LanguageCard());
            else _ = _machine.Bus.Expansions.Remove(0);
            _machine.Reset();
            _version++;
            return true;
        }
    }

    public bool SelectProfile(string profileId) => string.Equals(profileId, SelectedProfileId, StringComparison.OrdinalIgnoreCase);

    public void PowerCycle()
    {
        lock (_sync)
        {
            Apple2ExpansionBus expansions = _machine.Bus.Expansions;
            _machine = Apple2Machine.Create(_rom, expansions, cassette: _cassette);
            TotalCycles = 0;
            _version++;
        }
    }

    public void Reset() { lock (_sync) { _machine.Reset(); _version++; } }

    public bool StepFrame()
    {
        lock (_sync)
        {
            BreakpointHit = false;
            long budget = ClockHz / FramesPerSecond;
            long executed = 0;
            while (executed < budget && !BreakpointHit)
            {
                if (!_machine.Bus.KeyboardStrobe && _pendingInput.TryDequeue(out byte key)) _machine.Bus.SendKey(key);
                long cycles = _breakpoints.Count == 0
                    ? _machine.Machine.Run(Math.Min(InputSliceCycles, budget - executed), CancellationToken.None).CyclesExecuted
                    : _machine.Machine.RunInstruction();
                if (cycles <= 0) break;
                _machine.Bus.AdvanceCycles(cycles);
                executed += cycles;
                BreakpointHit = _breakpoints.Contains((ushort)_machine.Machine.Cpu.ProgramCounter);
            }

            TotalCycles += executed;
            _version++;
            return BreakpointHit;
        }
    }

    public void StepInstruction() { lock (_sync) { long cycles = _machine.Machine.RunInstruction(); _machine.Bus.AdvanceCycles(cycles); TotalCycles += cycles; _version++; } }

    public bool TypeText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        lock (_sync)
        {
            string input = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\n', '\r');
            if (input.Length == 0 || _pendingInput.Count + input.Length > MaxPendingInput) return false;
            int accepted = 0;
            foreach (char character in input)
            {
                if (character is >= ' ' and <= '~' or '\r' or '\u0002')
                {
                    _pendingInput.Enqueue(character == '\u0002' ? (byte)character : (byte)char.ToUpperInvariant(character));
                    accepted++;
                }
            }
            return accepted > 0;
        }
    }

    public string ReadScreenText()
    {
        lock (_sync)
        {
            System.Text.StringBuilder text = new(Rows * (Columns + 1));
            for (int row = 0; row < Rows; row++)
            {
                for (int column = 0; column < Columns; column++) text.Append(DecodeScreenCharacter(_machine.Bus.Peek((ushort)TextAddress(row, column))));
                if (row + 1 < Rows) text.Append('\n');
            }
            return text.ToString();
        }
    }

    public bool TryRender(ref long lastVersion, Span<uint> bgra)
    {
        if (bgra.Length != FrameWidth * FrameHeight) throw new ArgumentException("The buffer must hold one frame.", nameof(bgra));
        Span<byte> cells = stackalloc byte[Columns * Rows];
        lock (_sync)
        {
            if (lastVersion == _version) return false;
            lastVersion = _version;
            for (int row = 0; row < Rows; row++)
                for (int column = 0; column < Columns; column++)
                    cells[row * Columns + column] = _machine.Bus.Peek((ushort)TextAddress(row, column));
        }
        TextCellRenderer.Render(_font, cells, Columns, bgra, Foreground, Background);
        return true;
    }

    public IReadOnlyList<CpuRegisterSnapshot> ReadRegisters()
    {
        lock (_sync)
        {
            IDebuggableCpu cpu = (IDebuggableCpu)_machine.Machine.Cpu;
            return [new("PC", (uint)cpu.GetRegister("PC"), 16), new("A", (uint)cpu.GetRegister("A"), 8),
                new("X", (uint)cpu.GetRegister("X"), 8), new("Y", (uint)cpu.GetRegister("Y"), 8),
                new("SP", (uint)cpu.GetRegister("SP"), 8), new("P", (uint)cpu.GetRegister("P"), 8)];
        }
    }

    public byte[] ReadMemory(uint address, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        lock (_sync)
        {
            byte[] bytes = new byte[length];
            for (int i = 0; i < length; i++) bytes[i] = _machine.Bus.Peek(unchecked((ushort)(address + (uint)i)));
            return bytes;
        }
    }

    public string DisassembleAt(uint address, int instructionCount)
    {
        lock (_sync) return Disassembler6502.Disassemble((ushort)address, instructionCount, _machine.Bus.Peek,
            (ushort)_machine.Machine.Cpu.ProgramCounter, _breakpoints);
    }

    public bool ToggleBreakpoint(uint address)
    {
        lock (_sync)
        {
            if (_breakpoints.Add((ushort)address)) return true;
            _ = _breakpoints.Remove((ushort)address);
            return false;
        }
    }
    public void ClearBreakpoints() { lock (_sync) { _breakpoints.Clear(); BreakpointHit = false; } }
    public IReadOnlyList<uint> GetBreakpoints() { lock (_sync) return [.. _breakpoints.Order().Select(static item => (uint)item)]; }
    public CpuMonitorDefinition? MonitorDefinition => Mos6502Monitor.Instance;

    public void InsertTape(string path, bool writable = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!string.Equals(Path.GetExtension(path), ".wav", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Apple II cassette images must be WAV files.");
        if (File.Exists(path) && new FileInfo(path).Length > MaxTapeFileBytes) throw new InvalidDataException("The cassette image is too large.");
        if (!File.Exists(path) && !writable) throw new FileNotFoundException("Apple II cassette image was not found.", path);

        lock (MediaLocks.Sync)
        lock (_sync)
        {
            MediaLocks.Claim(this, "tape", path, writable);
            _cassette.Insert(path, writable);
            _version++;
        }
    }

    public bool ControlTape(string action)
    {
        ArgumentNullException.ThrowIfNull(action);
        lock (_sync)
        {
            if (!_cassette.Deck.HasTape) return false;
            switch (action.ToUpperInvariant())
            {
                case "PLAY": _cassette.Play(); break;
                case "RECORD": _cassette.Record(); break;
                case "STOP": _cassette.Stop(); break;
                case "REWIND": _cassette.Rewind(); break;
                case "EJECT": _cassette.Eject(); break;
                default: return false;
            }
            _version++;
            return true;
        }
    }

    public Apple2TapeStatus ReadTapeStatus()
    {
        lock (_sync)
        {
            CassetteDeck deck = _cassette.Deck;
            return new(deck.ImagePath, deck.ImageName, deck.Mode, deck.Position, deck.Length, deck.IsWritable);
        }
    }

    IReadOnlyList<MediaUse> IMediaHolder.MediaInUse
    {
        get
        {
            lock (_sync) return _cassette.Deck.ImagePath is { } path ? [new("tape", path, _cassette.Deck.IsWritable)] : [];
        }
    }

    public void Dispose() => MediaLocks.Unregister(this);

    public bool CanWriteMemory => true;
    public void WriteMemory(uint address, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        lock (_sync)
        {
            for (int i = 0; i < data.Length; i++) _machine.Machine.Bus.Write(unchecked((ushort)(address + (uint)i)), data[i]);
            _version++;
        }
    }

    public byte[] SaveState()
    {
        lock (_sync) return JsonSerializer.SerializeToUtf8Bytes(new Apple2SaveState(SaveStateVersion, TotalCycles,
            _machine.Machine.Cpu.Capture(), _machine.Bus.CaptureState()));
    }

    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        Apple2SaveState? state = JsonSerializer.Deserialize<Apple2SaveState>(data);
        if (state is not { Version: SaveStateVersion, Bus.Ram.Length: Apple2Bus.RamLength, Cpu: not null }) throw new InvalidDataException("Invalid Apple II state.");
        lock (_sync)
        {
            _machine.Bus.RestoreState(state.Bus);
            _machine.Machine.Cpu.Restore(state.Cpu);
            TotalCycles = state.TotalCycles;
            _version++;
        }
    }

    private static int TextAddress(int row, int column) => 0x0400 + ((row & 7) << 7) + ((row >> 3) * Columns) + column;

    private static char DecodeScreenCharacter(byte value)
    {
        int character = value & 0x3F;
        return (char)(character < 0x20 ? character + 0x40 : character);
    }

    private static RasterGlyphFont LoadCharacterFont()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "roms", RomFolder, CharacterRomFileName);
        return File.Exists(path) && new FileInfo(path).Length == 2048
            ? Apple2CharacterFont.Create(File.ReadAllBytes(path))
            : BuiltInRetroFont.Instance;
    }

    private static byte[] LoadRom()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "roms", RomFolder, RomFileName);
        if (File.Exists(path) && new FileInfo(path).Length == Apple2Machine.RomLength) return File.ReadAllBytes(path);
        return Apple2DiagnosticRom.Create();
    }
}
