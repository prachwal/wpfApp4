using System.Buffers.Binary;
using System.Text;
using WpfApp4.Emu.Devices.Ay;
using WpfApp4.Emu.Music.Contracts;

namespace WpfApp4.Emu.Music.Ay;

/// <summary>
/// Format YM (Leonard/Oxygene, ST-Sound): YM2!, YM3!, YM3b, YM4!, YM5!, YM6! — zapis rejestrów YM2149 klatka po klatce,
/// zwykle spakowany w archiwum LHA. YM5/YM6 zawierają efekty cyfrowe Atari ST (SID-voice, Sinus-SID, Digidrum, Sync-buzzer).
/// </summary>
public sealed class YmFormat : IMusicFormat
{
    private const int AtariClockHz = 2_000_000;
    private static readonly string[] Signatures = ["YM2!", "YM3!", "YM3b", "YM4!", "YM5!", "YM6!", "MIX1"];

    public string Name => "YM";

    public MusicChip Chip => MusicChip.Ay;

    public IReadOnlyList<string> Extensions { get; } = [".ym"];

    public bool Probe(ReadOnlySpan<byte> data, string fileName)
    {
        if (HasSignature(data)) return true;
        return LhaDecoder.IsArchive(data) && (fileName ?? "").EndsWith(".ym", StringComparison.OrdinalIgnoreCase);
    }

    public IMusicPlayer Load(byte[] data, string fileName)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (LhaDecoder.TryExtract(data, out var unpacked, out _)) data = unpacked;
        if (!HasSignature(data)) throw new MusicFormatException("To nie jest plik YM (brak sygnatury YM2!…YM6!).");
        var id = Encoding.ASCII.GetString(data, 0, 4);
        if (id == "MIX1") throw new MusicFormatException("Format YM MIX1 (zmiksowane próbki cyfrowe) nie jest obsługiwany.");
        var song = id switch
        {
            "YM2!" or "YM3!" => ParseOld(data, id, hasLoop: false),
            "YM3b" => ParseOld(data, id, hasLoop: true),
            _ => ParseExtended(data, id),
        };
        var info = new MusicInfo(
            song.Title, song.Author, "", id, MusicChip.Ay, 1, 1,
            TimeSpan.FromSeconds(song.Frames.Length / song.FrameRate),
            song.Comment,
            $"{song.ClockHz} Hz, {song.FrameRate:0.##} Hz, {song.Frames.Length} klatek, pętla od {song.LoopFrame}, przeplot: {(song.Interleaved ? "tak" : "nie")}, digidrumy: {song.Drums.Length}");
        return new AyFramePlayer(info, new YmSource(song, id[2] - '0'), AyVariant.Ym2149);
    }

    private static bool HasSignature(ReadOnlySpan<byte> data)
    {
        if (data.Length < 4) return false;
        var id = Encoding.ASCII.GetString(data[..4]);
        return Signatures.Contains(id, StringComparer.Ordinal);
    }

    private static YmSong ParseOld(byte[] data, string id, bool hasLoop)
    {
        var tail = hasLoop ? 4 : 0;
        var frames = (data.Length - 4 - tail) / 14;
        if (frames <= 0) throw new MusicFormatException($"Plik {id} nie zawiera klatek.");
        var loop = hasLoop ? (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(data.Length - 4)), int.MaxValue) : 0;
        return new YmSong(AyRecordedFrames.Split(data.AsSpan(4), frames, 14, interleaved: true), loop, AtariClockHz, 50, true, [], "", "", "");
    }

    private static YmSong ParseExtended(byte[] data, string id)
    {
        var reader = new AyFileReader(data, $"Plik {id} jest ucięty.") { Position = 4 };
        if (Encoding.ASCII.GetString(reader.Bytes(8)) != "LeOnArD!") throw new MusicFormatException($"Plik {id} ma błędny nagłówek (brak „LeOnArD!”).");
        var frames = reader.UInt32BigEndian();
        var attributes = reader.UInt32BigEndian();
        long drumCount, clock = AtariClockHz, rate = 50, loop;
        if (id == "YM4!")
        {
            drumCount = reader.UInt32BigEndian();
            loop = reader.UInt32BigEndian();
        }
        else
        {
            drumCount = reader.UInt16BigEndian();
            clock = reader.UInt32BigEndian();
            rate = reader.UInt16BigEndian();
            loop = reader.UInt32BigEndian();
            reader.Bytes(reader.UInt16BigEndian());
        }

        if (frames <= 0) throw new MusicFormatException($"Plik {id} nie zawiera klatek.");
        if (drumCount > 32) throw new MusicFormatException($"Plik {id} ma błędną liczbę digidrumów ({drumCount}).");
        var signed = (attributes & 2) != 0;
        var fourBit = (attributes & 4) != 0;
        var drums = new byte[drumCount][];
        for (var i = 0; i < drumCount; i++)
        {
            var size = reader.UInt32BigEndian();
            drums[i] = ToVolumeLevels(reader.Bytes((int)Math.Min(size, int.MaxValue)), signed, fourBit);
        }

        var title = reader.Asciiz();
        var author = reader.Asciiz();
        var comment = reader.Asciiz();
        if (frames * 16 > reader.Remaining) throw new MusicFormatException($"Plik {id} jest ucięty.");
        var interleaved = (attributes & 1) != 0;
        var registers = AyRecordedFrames.Split(reader.Bytes((int)frames * 16), (int)frames, 16, interleaved);
        return new YmSong(registers, loop < frames ? (int)loop : 0, clock is > 0 and <= 10_000_000 ? (int)clock : AtariClockHz, rate is > 0 and <= 1000 ? rate : 50, interleaved, drums, title, author, comment);
    }

    // Próbki digidrumów zamieniamy na 4-bitowe poziomy głośności, które odtwarzacz wpisuje do rejestru głośności kanału (jak procedura na Atari ST).
    private static byte[] ToVolumeLevels(ReadOnlySpan<byte> sample, bool signed, bool fourBit)
    {
        var levels = new byte[sample.Length];
        for (var i = 0; i < sample.Length; i++)
        {
            var value = signed ? sample[i] ^ 0x80 : sample[i];
            levels[i] = fourBit ? (byte)(value & 0x0F) : value == 0 ? (byte)0 : (byte)Math.Clamp((int)Math.Round(15 + 2 * Math.Log2(value / 255.0)), 0, 15);
        }

        return levels;
    }

    private sealed record YmSong(byte[][] Frames, int LoopFrame, int ClockHz, double FrameRate, bool Interleaved, byte[][] Drums, string Title, string Author, string Comment);

    /// <summary>Źródło klatek YM z efektami YM5/YM6 sterowanymi timerem MFP (2 457 600 Hz / preskaler / licznik).</summary>
    private sealed class YmSource(YmSong song, int version) : IAyFrameSource, IAyMidFrameEffects
    {
        private const double MfpClockHz = 2_457_600;
        private static readonly int[] MfpPrescalers = [0, 4, 10, 16, 50, 64, 100, 200];
        private static readonly byte[] SineLevels = BuildSine();
        private readonly AyRecordedFrames _stream = new(song.Frames, song.LoopFrame, song.ClockHz, song.FrameRate);
        private readonly VoiceEffect[] _voices = [new(), new(), new()];
        private readonly VoiceEffect _buzzer = new();

        public double FrameRateHz => _stream.FrameRateHz;

        public int ClockHz => _stream.ClockHz;

        public bool NextFrame(Span<byte> registers)
        {
            if (!_stream.NextFrame(registers)) return false;
            if (version >= 4) StartEffects(song.Frames[_stream.CurrentFrame]);
            return true;
        }

        public void Restart()
        {
            _stream.Restart();
            foreach (var voice in _voices) voice.Kind = EffectKind.None;
            _buzzer.Kind = EffectKind.None;
        }

        public void Advance(Ay38910 ay, long cycles)
        {
            for (var channel = 0; channel < 3; channel++)
            {
                var voice = _voices[channel];
                if (voice.Kind == EffectKind.None) continue;
                voice.Phase += cycles;
                while (voice.Kind != EffectKind.None && voice.Phase >= voice.Period)
                {
                    voice.Phase -= voice.Period;
                    voice.Tick();
                }

                ay.WriteRegister(8 + channel, voice.Level);
            }

            if (_buzzer.Kind == EffectKind.None) return;
            _buzzer.Phase += cycles;
            while (_buzzer.Phase >= _buzzer.Period)
            {
                _buzzer.Phase -= _buzzer.Period;
                ay.WriteRegister(13, _buzzer.Volume); // zapis R13 restartuje obwiednię
            }
        }

        private void StartEffects(byte[] frame)
        {
            foreach (var voice in _voices)
            {
                if (voice.Kind is EffectKind.Sid or EffectKind.SineSid) voice.Kind = EffectKind.Stopped;
            }

            var buzzerWasOn = _buzzer.Kind == EffectKind.Buzzer;
            _buzzer.Kind = EffectKind.None;
            if (version == 6)
            {
                StartYm6Effect(frame, frame[1], frame[6], frame[14], buzzerWasOn);
                StartYm6Effect(frame, frame[3], frame[8], frame[15], buzzerWasOn);
            }
            else
            {
                var sidVoice = (frame[1] >> 4) & 3;
                if (sidVoice != 0) Start(_voices[sidVoice - 1], EffectKind.Sid, frame[6], frame[14], frame[8 + sidVoice - 1] & 15, null);
                var drumVoice = (frame[3] >> 4) & 3;
                if (drumVoice != 0) StartDrum(_voices[drumVoice - 1], frame[8 + drumVoice - 1] & 31, frame[8], frame[15]);
            }

            foreach (var voice in _voices)
            {
                if (voice.Kind == EffectKind.Stopped) voice.Kind = EffectKind.None;
            }
        }

        private void StartYm6Effect(byte[] frame, byte code, byte prescaler, byte count, bool buzzerWasOn)
        {
            if ((code & 0x30) == 0) return;
            var channel = ((code & 0x30) >> 4) - 1;
            var volume = frame[8 + channel];
            switch (code & 0xC0)
            {
                case 0x00: Start(_voices[channel], EffectKind.Sid, prescaler, count, volume & 15, null); break;
                case 0x80: Start(_voices[channel], EffectKind.SineSid, prescaler, count, volume & 15, null); break;
                case 0x40: StartDrum(_voices[channel], volume & 31, prescaler, count); break;
                default:
                    if (buzzerWasOn) _buzzer.Kind = EffectKind.Buzzer;
                    Start(_buzzer, EffectKind.Buzzer, prescaler, count, volume & 15, null);
                    break;
            }
        }

        private void StartDrum(VoiceEffect voice, int drum, byte prescaler, byte count)
        {
            if (drum >= song.Drums.Length || song.Drums[drum].Length == 0) return;
            voice.Kind = EffectKind.None; // digidrum zawsze startuje od początku próbki
            Start(voice, EffectKind.Drum, prescaler, count, 0, song.Drums[drum]);
        }

        private void Start(VoiceEffect voice, EffectKind kind, byte prescaler, byte count, int volume, byte[]? sample)
        {
            var divider = MfpPrescalers[(prescaler >> 5) & 7] * count;
            if (divider == 0) return;
            var continuing = voice.Kind == EffectKind.Stopped && voice.Previous == kind || voice.Kind == kind && kind == EffectKind.Buzzer;
            voice.Period = song.ClockHz * divider / MfpClockHz;
            voice.Volume = (byte)volume;
            voice.Sample = sample;
            if (!continuing)
            {
                voice.Phase = 0;
                voice.Step = 0;
            }

            voice.Kind = voice.Previous = kind;
        }

        private static byte[] BuildSine()
        {
            var levels = new byte[8];
            for (var i = 0; i < 8; i++) levels[i] = (byte)Math.Round(15 * (1 + Math.Sin(2 * Math.PI * i / 8)) / 2);
            return levels;
        }

        private enum EffectKind { None, Stopped, Sid, SineSid, Drum, Buzzer }

        private sealed class VoiceEffect
        {
            public EffectKind Kind { get; set; }
            public EffectKind Previous { get; set; }
            public double Period { get; set; } = 1;
            public double Phase { get; set; }
            public int Step { get; set; }
            public byte Volume { get; set; }
            public byte[]? Sample { get; set; }

            /// <summary>Poziom głośności kanału w tej chwili.</summary>
            public byte Level => Kind switch
            {
                EffectKind.Sid => (Step & 1) == 0 ? Volume : (byte)0,
                EffectKind.SineSid => (byte)(Volume * SineLevels[Step & 7] / 15),
                EffectKind.Drum => Sample![Math.Min(Step, Sample.Length - 1)],
                _ => 0,
            };

            /// <summary>Przerwanie timera MFP: SID przełącza głośność, Sinus-SID idzie o krok tablicy, digidrum o próbkę.</summary>
            public void Tick()
            {
                Step++;
                if (Kind == EffectKind.Drum && Step >= Sample!.Length) Kind = EffectKind.None;
            }
        }
    }
}
