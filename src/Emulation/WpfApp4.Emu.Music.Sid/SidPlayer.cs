using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Devices.Sid;
using WpfApp4.Emu.Music.Contracts;

namespace WpfApp4.Emu.Music.Sid;

/// <summary>
/// Odtwarzacz PSID/RSID: procesor 6502 (<see cref="Cpu6502"/>) wykonuje program utworu w mini-C64 (<see cref="PsidMachine"/>), a układy SID są taktowane
/// cykl w cykl i próbkowane z częstotliwością 44,1 kHz. Przebieg jak w sidplay: init z A = numer podutworu − 1 (powrót przez RTS do pętli „JMP *”
/// w wolnej stronie pamięci), potem dla PSID z adresem play — wywołanie play co klatkę (VBL 50/60 Hz) albo przy każdym przepełnieniu timera A CIA1,
/// a dla RSID i PSID z play = 0 — zwykłe przerwania IRQ/NMI ustawione przez sam program.
/// </summary>
public sealed class SidPlayer : IMusicPlayer, IChipRevisionSelectable
{
    public const string RevisionAuto = "Auto";
    public const string RevisionMos6581 = "MOS 6581";
    public const string RevisionMos8580 = "MOS 8580";
    private static readonly string[] Revisions = [RevisionAuto, RevisionMos6581, RevisionMos8580];
    private const int OutputRate = 44_100;
    private const byte InterruptDisable = 0x04;
    private const double DcBlockPole = 0.995;
    private readonly PsidHeader _header;
    private readonly PsidMachine _machine;
    private readonly Cpu6502 _cpu;
    private readonly ushort _idleAddress;
    private readonly string[] _voiceNames;
    private readonly double _cyclesPerSample;
    private double _cycleBudget;
    private long _samples;
    private bool _ciaSpeed;
    private bool _initReturned;
    private bool _playPending;
    private bool _mustStep;
    private bool _previousNmi;
    private double _previousInput;
    private double _previousOutput;

    public SidPlayer(PsidHeader header, string format)
    {
        _header = header ?? throw new ArgumentNullException(nameof(header));
        _machine = new PsidMachine(header);
        _cpu = new Cpu6502(_machine);
        _idleAddress = (ushort)(FindDriverPage(header) << 8);
        _cyclesPerSample = _machine.ClockHz / OutputRate;
        _voiceNames = Enumerable.Range(1, header.Models.Count * 3).Select(static voice => $"Głos {voice}").ToArray();
        Info = new MusicInfo(header.Title, header.Author, header.Released, format, MusicChip.Sid, header.Songs, header.StartSong, null,
            Details: Describe(header));
        CurrentSong = header.StartSong;
        Restart();
    }

    public MusicInfo Info { get; }

    public int SampleRate => OutputRate;

    public IReadOnlyList<string> VoiceNames => _voiceNames;

    public IReadOnlyList<string> AvailableChipRevisions => Revisions;

    public string SelectedChipRevision { get; private set; } = RevisionAuto;

    public void SelectChipRevision(string revision)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(revision);
        SelectedChipRevision = revision;
        for (int i = 0; i < _machine.Sids.Length; i++)
        {
            _machine.Sids[i].Model = revision switch
            {
                RevisionMos6581 => SidModel.Mos6581,
                RevisionMos8580 => SidModel.Mos8580,
                _ => _header.Models[i],
            };
        }
    }

    public int CurrentSong { get; private set; }

    public TimeSpan Position => TimeSpan.FromSeconds((double)_samples / OutputRate);

    /// <summary>Pliki SID nie mają zapisanego końca — odtwarzanie trwa, dopóki użytkownik go nie przerwie.</summary>
    public bool Ended => false;

    /// <summary>Liczba wywołań procedury play od startu podutworu (tylko PSID z adresem play; diagnostyka i testy).</summary>
    public long PlayCalls { get; private set; }

    public void SelectSong(int song)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(song, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(song, _header.Songs);
        CurrentSong = song;
        Restart();
    }

    public void Restart()
    {
        _machine.Reset();
        _cpu.Reset();
        _ciaSpeed = _header.UsesCiaTimer(CurrentSong);
        _cycleBudget = 0;
        _samples = 0;
        _initReturned = false;
        _playPending = false;
        _mustStep = false;
        _previousNmi = false;
        _previousInput = _previousOutput = 0;
        PlayCalls = 0;

        // Pętla bezczynności „JMP *” sterownika: tu wraca init/play i tu czeka procesor między przerwaniami.
        _machine.PokeRam(_idleAddress, 0x4C);
        _machine.PokeRam((ushort)(_idleAddress + 1), (byte)_idleAddress);
        _machine.PokeRam((ushort)(_idleAddress + 2), (byte)(_idleAddress >> 8));

        _cpu.SetRegister("SP", 0xFF);
        _cpu.SetRegister("A", CurrentSong - 1);
        _cpu.SetRegister("X", 0);
        _cpu.SetRegister("Y", 0);
        CallSubroutine(_header.InitAddress);
    }

    /// <summary>Odczyt RAM emulowanego C64 bez bankowania i skutków ubocznych (diagnostyka i testy).</summary>
    public byte PeekMemory(ushort address) => _machine.PeekRam(address);

    public void Render(short[] master, short[][]? voices, int count)
    {
        ArgumentNullException.ThrowIfNull(master);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, master.Length);
        var sids = _machine.Sids;
        for (var index = 0; index < count; index++)
        {
            _cycleBudget += _cyclesPerSample;
            while (_cycleBudget >= 1) _cycleBudget -= RunSlice((int)_cycleBudget);

            double mix = 0;
            for (var chip = 0; chip < sids.Length; chip++)
            {
                var sid = sids[chip];
                mix += sid.RenderSample();
                if (voices is null) continue;
                for (var voice = 0; voice < 3; voice++)
                {
                    var target = chip * 3 + voice;
                    if (target >= voices.Length) break;
                    voices[target][index] = (short)((sid.RawOscillator(voice) - 0x800) * sid.RawEnvelope(voice) * 8 / 255);
                }
            }

            master[index] = ToPcm(DcBlock(mix / sids.Length));
            _samples++;
        }
    }

    public IReadOnlyList<(string Name, byte Value)> ReadRegisters()
    {
        var sid = _machine.Sids[0];
        var registers = new (string, byte)[25];
        for (var offset = 0; offset < registers.Length; offset++) registers[offset] = ($"$D4{offset:X2}", sid.RawRegister(offset));
        return registers;
    }

    public void Dispose() { }

    /// <summary>Wykonuje jedną instrukcję (albo przestój w pętli bezczynności) i taktuje resztę maszyny; zwraca liczbę cykli.</summary>
    private int RunSlice(int maxCycles)
    {
        var cycles = 0;
        if (!IsParked() && !_cpu.Halted)
        {
            _mustStep = false;
            cycles = _cpu.Step().Cycles;
        }

        // Pętla „JMP *” niczego nie zmienia, więc zamiast ją emulować przesuwamy tylko zegar urządzeń (do najbliższej próbki).
        if (cycles == 0) cycles = Math.Max(1, maxCycles);
        AdvanceDevices(cycles);

        if (_cpu.ProgramCounter == _idleAddress)
        {
            if (!_initReturned)
            {
                _initReturned = true;
                // RSID i PSID bez play: po init procesor czeka z odblokowanymi przerwaniami (CLI), resztę robi program.
                if (_header.IsRsid || _header.PlayAddress == 0) SetInterruptDisable(false);
            }

            if (_playPending && _header.PlayAddress != 0 && !_header.IsRsid)
            {
                _playPending = false;
                PlayCalls++;
                CallSubroutine(_header.PlayAddress);
            }
        }

        return cycles;
    }

    private bool IsParked()
    {
        if (_mustStep || _cpu.ProgramCounter != _idleAddress) return false;
        if (!_machine.Vic.Irq && !_machine.Cia1.IrqAsserted) return true;
        return (_cpu.GetRegister("P") & InterruptDisable) != 0;
    }

    private void AdvanceDevices(int cycles)
    {
        var machine = _machine;
        var newFrame = machine.Vic.Advance(cycles);
        machine.Cia1.Advance(cycles);
        machine.Cia2.Advance(cycles);
        foreach (var sid in machine.Sids)
        {
            for (var cycle = 0; cycle < cycles; cycle++) sid.Tick();
        }

        if (_header.PlayAddress != 0 && !_header.IsRsid)
        {
            if (_ciaSpeed)
            {
                // Sterownik sidplay wywołuje play z przerwania timera A CIA1 i kasuje je odczytem $DC0D — robimy to samo.
                if ((machine.Cia1.Peek(0x0D) & 0x01) != 0)
                {
                    machine.Cia1.Read(0x0D);
                    _playPending = true;
                }
            }
            else if (newFrame)
            {
                _playPending = true;
            }
        }

        _cpu.SetIrq(machine.Vic.Irq || machine.Cia1.IrqAsserted);
        var nmi = machine.Cia2.IrqAsserted;
        if (nmi && !_previousNmi)
        {
            _cpu.RaiseNmi();
            _mustStep = true;
        }

        _previousNmi = nmi;
    }

    /// <summary>Emulowany JSR: na stos trafia adres powrotu do pętli bezczynności, $01 jak w sidplay, flaga I ustawiona.</summary>
    private void CallSubroutine(ushort address)
    {
        if (!_header.IsRsid)
        {
            var bank = BankFor(address);
            if (bank != 0) _machine.SetBankRegister(bank);
        }

        var returnAddress = (ushort)(_idleAddress - 1);
        var stack = (byte)_cpu.GetRegister("SP");
        _machine.PokeRam((ushort)(0x0100 | stack), (byte)(returnAddress >> 8));
        stack--;
        _machine.PokeRam((ushort)(0x0100 | stack), (byte)returnAddress);
        stack--;
        _cpu.SetRegister("SP", stack);
        _cpu.SetRegister("PC", address);
        SetInterruptDisable(true);
        _mustStep = true;
    }

    private void SetInterruptDisable(bool disabled)
    {
        var flags = _cpu.GetRegister("P");
        _cpu.SetRegister("P", disabled ? flags | InterruptDisable : flags & ~InterruptDisable);
    }

    /// <summary>Wartość $01 wg sidplay (iomap): kod poniżej $A000 → $37, pod BASIC → $36, pod I/O → $34, pod KERNAL → $35.</summary>
    internal static byte BankFor(ushort address) => address switch
    {
        0 => 0,
        < 0xA000 => 0x37,
        < 0xD000 => 0x36,
        >= 0xE000 => 0x35,
        _ => 0x34,
    };

    /// <summary>
    /// Strona na pętlę sterownika: wskazana w nagłówku (startPage, v2+), a gdy jej brak — ostatnia strona największego wolnego obszaru
    /// $0400–$CFFF z pominięciem danych utworu i $A000–$BFFF (w razie braku miejsca — $03xx, bufor magnetofonu).
    /// </summary>
    internal static int FindDriverPage(PsidHeader header)
    {
        if (header.Version >= 2 && header.StartPage is not 0 and not 0xFF && header.PageLength > 0) return header.StartPage;
        var firstUsed = header.LoadAddress >> 8;
        var lastUsed = (header.LoadAddress + header.Data.Length - 1) >> 8;
        int bestEnd = -1, bestLength = 0, runLength = 0;
        for (var page = 0x04; page <= 0xCF; page++)
        {
            var free = (page < firstUsed || page > lastUsed) && page is < 0xA0 or > 0xBF;
            runLength = free ? runLength + 1 : 0;
            if (runLength > bestLength)
            {
                bestLength = runLength;
                bestEnd = page;
            }
        }

        return bestEnd >= 0 ? bestEnd : 0x03;
    }

    private static string Describe(PsidHeader header)
    {
        var chips = string.Join(", ", header.Models.Select((model, index) =>
            $"{(model == SidModel.Mos8580 ? "8580" : "6581")} @ ${header.SidAddresses[index]:X4}"));
        var play = header.PlayAddress == 0 ? "przerwania programu" : $"${header.PlayAddress:X4}";
        return $"{(header.Clock == SidClock.Ntsc ? "NTSC" : "PAL")}, SID: {chips}; ładowanie ${header.LoadAddress:X4}–${header.LoadAddress + header.Data.Length - 1:X4}, init ${header.InitAddress:X4}, play {play}";
    }

    private double DcBlock(double input)
    {
        var output = input - _previousInput + DcBlockPole * _previousOutput;
        _previousInput = input;
        _previousOutput = output;
        return output;
    }

    private static short ToPcm(double value) => (short)Math.Clamp((int)Math.Round(value), short.MinValue, short.MaxValue);
}
