using System.Buffers.Binary;
using System.Text;
using WpfApp4.Emu.Machines.Amiga;
using WpfApp4.Emu.Music.Contracts;

namespace WpfApp4.Emu.Music.Paula;

/// <summary>Format IFF 8SVX (8-Bit Sampled Voice) Amigi — obsługa nieskompresowanego PCM 8-bit oraz kompresji Fibonacci-delta.</summary>
public sealed class SvxFormat : IMusicFormat
{
    public string Name => "Amiga 8SVX";

    public MusicChip Chip => MusicChip.Paula;

    public IReadOnlyList<string> Extensions { get; } = [".8svx", ".iff"];

    public bool Probe(ReadOnlySpan<byte> data, string fileName) =>
        data.Length >= 12
        && data[..4].SequenceEqual("FORM"u8)
        && data.Slice(8, 4).SequenceEqual("8SVX"u8);

    public IMusicPlayer Load(byte[] data, string fileName)
    {
        ArgumentNullException.ThrowIfNull(data);
        return SvxPlayer.Load(data);
    }
}

/// <summary>Odtwarzacz próbek Amiga IFF 8SVX na kanale AUD0 układu <see cref="AmigaPaulaAudio"/>.</summary>
public sealed class SvxPlayer : IMusicPlayer, IChipRevisionSelectable
{
    private const double CpuClock = 7_093_790.0;
    private const double ColorClock = CpuClock / 2.0;
    private const int OutputRate = 44_100;
    private const int MaxChipRamBytes = 512 * 1024;
    private const int VoiceScratchSize = 4096;

    private static readonly sbyte[] FibonacciTable = [-34, -21, -13, -8, -5, -3, -2, -1, 0, 1, 2, 3, 5, 8, 13, 21];
    private static readonly string[] Voices = ["AUD0 (L)"];

    private readonly AmigaPaulaAudio _paula = new();
    private readonly byte[] _chipRam;
    private readonly ushort _period;
    private readonly byte _volume;
    private readonly ushort _initialWords;
    private readonly uint _loopOffset;
    private readonly ushort _loopWords;
    private readonly bool _isLooping;
    private readonly short[][] _voiceScratch = [new short[VoiceScratchSize], new short[VoiceScratchSize], new short[VoiceScratchSize], new short[VoiceScratchSize]];

    private double _cycleBudget;
    private long _renderedSamples;
    private int _irqCount;
    private bool _sampleFinished;
    private bool _ended;

    private SvxPlayer(
        MusicInfo info,
        byte[] chipRam,
        ushort period,
        byte volume,
        ushort initialWords,
        uint loopOffset,
        ushort loopWords,
        bool isLooping)
    {
        Info = info;
        _chipRam = chipRam;
        _period = period;
        _volume = volume;
        _initialWords = initialWords;
        _loopOffset = loopOffset;
        _loopWords = loopWords;
        _isLooping = isLooping;
        _paula.Attach(ReadChipRam, OnPaulaInterrupt);
        Restart();
    }

    public MusicInfo Info { get; }

    public int SampleRate => OutputRate;

    public IReadOnlyList<string> VoiceNames => Voices;

    public int CurrentSong => 1;

    public TimeSpan Position => TimeSpan.FromSeconds((double)_renderedSamples / OutputRate);

    public bool Ended => _ended;

    public IReadOnlyList<string> AvailableChipRevisions => PaulaRevision.Available;

    public string SelectedChipRevision { get; private set; } = PaulaRevision.Auto;

    public void SelectChipRevision(string revision)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(revision);
        SelectedChipRevision = revision;
        _paula.SetFilterEnabled(PaulaRevision.ResolveFilter(SelectedChipRevision, songFilter: false));
    }

    public void SelectSong(int song)
    {
        if (song != 1) throw new ArgumentOutOfRangeException(nameof(song), "Plik 8SVX ma jeden utwór.");
        Restart();
    }

    public void Restart()
    {
        _paula.Reset();
        _paula.EnableVoiceCapture();
        _paula.SetFilterEnabled(PaulaRevision.ResolveFilter(SelectedChipRevision, songFilter: false));
        _cycleBudget = 0;
        _renderedSamples = 0;
        _irqCount = 0;
        _sampleFinished = false;
        _ended = false;

        // Wyzwalamy kanał 0 (AUD0): wyłączenie DMA -> wpis startowy -> włączenie i zatrzaśnięcie -> wpis pętli/ciszy.
        _paula.SetControl(0x0200, 0);
        _paula.Advance(1);

        _paula.WriteRegister(0x0A0, 0);
        _paula.WriteRegister(0x0A2, 2);
        _paula.WriteRegister(0x0A4, _initialWords);
        _paula.WriteRegister(0x0A6, _period);
        _paula.WriteRegister(0x0A8, _volume);

        _paula.SetControl(0x0201, 0);
        _paula.Advance(2);

        _paula.WriteRegister(0x0A0, (ushort)((_loopOffset >> 16) & 0x07));
        _paula.WriteRegister(0x0A2, (ushort)(_loopOffset & 0xFFFF));
        _paula.WriteRegister(0x0A4, _loopWords);
    }

    public void Render(short[] master, short[][]? voices, int count)
    {
        ArgumentNullException.ThrowIfNull(master);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, master.Length);

        if (voices is not null)
        {
            for (int ch = 0; ch < Voices.Length && ch < voices.Length; ch++)
            {
                ArgumentNullException.ThrowIfNull(voices[ch]);
                ArgumentOutOfRangeException.ThrowIfGreaterThan(count, voices[ch].Length);
            }
        }

        int done = 0;
        while (done < count)
        {
            int remaining = count - done;
            int chunk = Math.Min(remaining, VoiceScratchSize);
            int got = ReadFromPaula(master.AsSpan(done, chunk), voices, done, chunk);
            if (got > 0)
            {
                done += got;
                _renderedSamples += got;
                continue;
            }

            if (_ended || (!_isLooping && _sampleFinished))
            {
                _ended = true;
                master.AsSpan(done, remaining).Clear();
                if (voices is not null)
                {
                    for (int ch = 0; ch < 4 && ch < voices.Length; ch++)
                    {
                        if (voices[ch].Length >= done + remaining)
                        {
                            voices[ch].AsSpan(done, remaining).Clear();
                        }
                    }
                }

                break;
            }

            // Krokujemy układ Paula po ~1 próbce wyjściowej (~161 cykli CPU), aby nie gubić przebiegu fali między próbkami.
            _cycleBudget += CpuClock / OutputRate;
            long cycles = (long)_cycleBudget;
            _cycleBudget -= cycles;
            _paula.Advance(Math.Max(1, cycles));

            if (!_isLooping && _sampleFinished)
            {
                // Opróżniamy ostatnie próbki już wyprodukowane w kolejce Paula przed oznaczeniem końca.
                int tailMax = Math.Min(remaining, VoiceScratchSize);
                int tail = ReadFromPaula(master.AsSpan(done, tailMax), voices, done, tailMax);
                if (tail > 0)
                {
                    done += tail;
                    _renderedSamples += tail;
                }

                _ended = true;
            }
        }
    }

    public IReadOnlyList<(string Name, byte Value)> ReadRegisters() => PaulaRevision.ReadRegisters(_paula);

    public void Dispose() { }

    internal static SvxPlayer Load(byte[] data)
    {
        if (data.Length < 12 || !data.AsSpan(0, 4).SequenceEqual("FORM"u8) || !data.AsSpan(8, 4).SequenceEqual("8SVX"u8))
        {
            throw new MusicFormatException("Nieprawidłowy nagłówek IFF 8SVX.");
        }

        uint formSize = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(4, 4));
        if (formSize < 4 || 8L + formSize > data.Length)
        {
            throw new MusicFormatException("Plik IFF 8SVX jest ucięty lub ma nieprawidłowy rozmiar FORM.");
        }

        int formEnd = (int)(8L + formSize);
        int offset = 12;

        bool hasVhdr = false;
        uint oneShotHi = 0, repeatHi = 0;
        ushort samplesPerSec = 0;
        byte compression = 0;
        uint vhdrVolume = 0x10000;

        byte[]? bodyRaw = null;
        string title = "", author = "", released = "", comment = "";

        while (offset < formEnd)
        {
            if (offset + 8 > formEnd)
            {
                throw new MusicFormatException("Niekompletny nagłówek bloku IFF 8SVX.");
            }

            ReadOnlySpan<byte> chunkId = data.AsSpan(offset, 4);
            uint chunkSize = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset + 4, 4));
            offset += 8;

            if (offset + (long)chunkSize > formEnd)
            {
                throw new MusicFormatException("Blok IFF 8SVX wykracza poza koniec pliku.");
            }

            ReadOnlySpan<byte> payload = data.AsSpan(offset, (int)chunkSize);

            if (chunkId.SequenceEqual("VHDR"u8))
            {
                if (payload.Length < 20)
                {
                    throw new MusicFormatException("Nagłówek VHDR w pliku 8SVX jest za krótki.");
                }

                oneShotHi = BinaryPrimitives.ReadUInt32BigEndian(payload[0..4]);
                repeatHi = BinaryPrimitives.ReadUInt32BigEndian(payload[4..8]);
                samplesPerSec = BinaryPrimitives.ReadUInt16BigEndian(payload[12..14]);
                compression = payload[15];
                vhdrVolume = BinaryPrimitives.ReadUInt32BigEndian(payload[16..20]);
                hasVhdr = true;
            }
            else if (chunkId.SequenceEqual("NAME"u8))
            {
                title = ReadText(payload);
            }
            else if (chunkId.SequenceEqual("AUTH"u8))
            {
                author = ReadText(payload);
            }
            else if (chunkId.SequenceEqual("(c) "u8))
            {
                released = ReadText(payload);
            }
            else if (chunkId.SequenceEqual("ANNO"u8))
            {
                string anno = ReadText(payload);
                if (anno.Length > 0)
                {
                    comment = comment.Length == 0 ? anno : $"{comment}\n{anno}";
                }
            }
            else if (chunkId.SequenceEqual("BODY"u8))
            {
                bodyRaw = payload.ToArray();
            }

            offset += (int)chunkSize;
            if ((chunkSize & 1) != 0 && offset < formEnd)
            {
                offset++;
            }
        }

        if (!hasVhdr)
        {
            throw new MusicFormatException("Plik 8SVX nie zawiera wymaganego bloku VHDR.");
        }

        if (samplesPerSec == 0)
        {
            throw new MusicFormatException("Nieprawidłowa częstotliwość próbkowania w nagłówku VHDR.");
        }

        if (bodyRaw is null || bodyRaw.Length == 0)
        {
            throw new MusicFormatException("Plik 8SVX nie zawiera danych dźwiękowych BODY.");
        }

        byte[] pcm = compression switch
        {
            0 => bodyRaw,
            1 => DecodeFibonacciDelta(bodyRaw),
            _ => throw new MusicFormatException($"Nieobsługiwany typ kompresji 8SVX: {compression}."),
        };

        int oneShotBytes;
        int repeatBytes;
        if (oneShotHi == 0 && repeatHi == 0)
        {
            oneShotBytes = pcm.Length;
            repeatBytes = 0;
        }
        else
        {
            oneShotBytes = (int)Math.Min(oneShotHi, (uint)pcm.Length);
            int remaining = pcm.Length - oneShotBytes;
            repeatBytes = (int)Math.Min(repeatHi, (uint)remaining);
        }

        int totalPlayableBytes = oneShotBytes + repeatBytes;
        if (totalPlayableBytes < 2)
        {
            throw new MusicFormatException("Próbka 8SVX jest zbyt krótka do odtworzenia.");
        }

        // Parzysta długość w słowach 16-bitowych dla DMA Pauli; 2 pierwsze bajty Chip RAM to cisza pod adresem 0.
        int paddedPlayableBytes = (totalPlayableBytes + 1) & ~1;
        if (2 + paddedPlayableBytes > MaxChipRamBytes)
        {
            throw new MusicFormatException("Rozmiar próbki 8SVX przekracza 512 KB pamięci Chip RAM układu Paula.");
        }

        byte[] chipRam = new byte[2 + paddedPlayableBytes];
        pcm.AsSpan(0, totalPlayableBytes).CopyTo(chipRam.AsSpan(2));

        bool isLooping = repeatBytes >= 2;
        ushort initialWords = (ushort)(paddedPlayableBytes / 2);
        uint loopOffset;
        ushort loopWords;

        if (isLooping)
        {
            int alignedRepeat = repeatBytes & ~1;
            loopOffset = 2u + (uint)oneShotBytes;
            loopWords = (ushort)Math.Max(1, alignedRepeat / 2);
        }
        else
        {
            loopOffset = 0;
            loopWords = 1;
        }

        ushort period = (ushort)Math.Clamp((int)Math.Round(ColorClock / samplesPerSec), 113, 65535);
        byte volume = (byte)Math.Clamp((int)Math.Round(vhdrVolume * 64.0 / 0x10000), 0, 64);

        TimeSpan? duration = isLooping ? null : TimeSpan.FromSeconds((double)oneShotBytes / samplesPerSec);
        string format = compression == 1 ? "IFF 8SVX (Fibonacci)" : "IFF 8SVX";
        string details = $"{samplesPerSec} Hz, {(isLooping ? "pętla" : "jednorazowa")}";
        var info = new MusicInfo(title, author, released, format, MusicChip.Paula, 1, 1, duration, comment, details);

        return new SvxPlayer(info, chipRam, period, volume, initialWords, loopOffset, loopWords, isLooping);
    }

    private static byte[] DecodeFibonacciDelta(byte[] body)
    {
        if (body.Length < 3)
        {
            throw new MusicFormatException("Uszkodzone lub puste dane Fibonacci-delta w bloku BODY.");
        }

        sbyte value = unchecked((sbyte)body[1]);
        byte[] output = new byte[(body.Length - 2) * 2];
        int outPos = 0;
        for (int i = 2; i < body.Length; i++)
        {
            byte packed = body[i];
            value = unchecked((sbyte)(value + FibonacciTable[(packed >> 4) & 0x0F]));
            output[outPos++] = (byte)value;
            value = unchecked((sbyte)(value + FibonacciTable[packed & 0x0F]));
            output[outPos++] = (byte)value;
        }

        return output;
    }

    private static string ReadText(ReadOnlySpan<byte> payload)
    {
        int len = payload.IndexOf((byte)0);
        ReadOnlySpan<byte> slice = len >= 0 ? payload[..len] : payload;
        var sb = new StringBuilder(slice.Length);
        foreach (byte b in slice)
        {
            sb.Append(b is >= 0x20 and < 0x7F ? (char)b : ' ');
        }

        return sb.ToString().Trim();
    }

    private byte ReadChipRam(uint address) =>
        address < (uint)_chipRam.Length ? _chipRam[address] : (byte)0;

    private void OnPaulaInterrupt(int irq, bool assert)
    {
        if (irq == 7 && assert)
        {
            _irqCount++;
            // IRQ #1 to start DMA; IRQ #2 oznacza przeładowanie wskaźnika po zakończeniu całej próbki.
            if (!_isLooping && _irqCount >= 2)
            {
                _sampleFinished = true;
            }
        }
    }

    private int ReadFromPaula(Span<short> masterSpan, short[][]? voices, int voiceOffset, int maxFrames)
    {
        if (voices is null)
        {
            return _paula.ReadMonoAndVoices(masterSpan, null, maxFrames);
        }

        int got = _paula.ReadMonoAndVoices(masterSpan, _voiceScratch, maxFrames);
        if (got > 0)
        {
            for (int ch = 0; ch < 4 && ch < voices.Length; ch++)
            {
                if (voices[ch].Length >= voiceOffset + got)
                {
                    _voiceScratch[ch].AsSpan(0, got).CopyTo(voices[ch].AsSpan(voiceOffset, got));
                }
            }
        }

        return got;
    }
}
