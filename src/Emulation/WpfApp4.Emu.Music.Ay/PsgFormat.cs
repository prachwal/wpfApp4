using WpfApp4.Emu.Music.Contracts;

namespace WpfApp4.Emu.Music.Ay;

/// <summary>
/// Format PSG (zrzut zapisów do AY z emulatorów ZX Spectrum): nagłówek „PSG”+0x1A, wersja i częstotliwość klatek (16 B),
/// potem strumień: 0xFF — koniec klatki, 0xFE n — n×4 klatek, 0xFD — koniec utworu, 0…15 — numer rejestru i wartość.
/// </summary>
public sealed class PsgFormat : IMusicFormat
{
    private const int HeaderSize = 16;
    private const int MaxFrames = 1_000_000;

    public string Name => "PSG";

    public MusicChip Chip => MusicChip.Ay;

    public IReadOnlyList<string> Extensions { get; } = [".psg"];

    public bool Probe(ReadOnlySpan<byte> data, string fileName) => HasSignature(data);

    public IMusicPlayer Load(byte[] data, string fileName)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (!HasSignature(data)) throw new MusicFormatException("To nie jest plik PSG (brak sygnatury „PSG”).");
        if (data.Length < HeaderSize) throw new MusicFormatException("Plik PSG jest ucięty.");
        var version = data[4];
        var rate = version >= 10 && data[5] != 0 ? data[5] : 50;
        var frames = new List<byte[]>();
        var registers = new byte[14];
        var pending = false;
        var envelope = (byte)0xFF;
        void Emit(int count)
        {
            if (count == 0) return;
            if (frames.Count + count > MaxFrames) throw new MusicFormatException("Plik PSG jest za długi (ponad 1 000 000 klatek).");
            for (var i = 0; i < count; i++)
            {
                var frame = (byte[])registers.Clone();
                frame[13] = i == 0 ? envelope : (byte)0xFF;
                frames.Add(frame);
            }

            envelope = 0xFF;
            pending = false;
        }

        var position = HeaderSize;
        while (position < data.Length)
        {
            var command = data[position++];
            if (command == 0xFD) break;
            if (command == 0xFF) { Emit(1); continue; }
            if (command == 0xFE)
            {
                if (position >= data.Length) break;
                Emit(data[position++] * 4);
                continue;
            }

            if (position >= data.Length) break;
            var value = data[position++];
            pending = true;
            if (command == 13) envelope = (byte)(value & 0x0F);
            else if (command < 13) registers[command] = value;
        }

        if (pending) Emit(1);
        if (frames.Count == 0) throw new MusicFormatException("Plik PSG nie zawiera klatek.");
        var info = new MusicInfo("", "", "", "PSG", MusicChip.Ay, 1, 1, TimeSpan.FromSeconds(frames.Count / (double)rate), "",
            $"wersja {version}, {rate} Hz, {frames.Count} klatek");
        return new AyFramePlayer(info, new AyRecordedFrames([.. frames], -1, Devices.Ay.Ay38910.DefaultClockHz, rate));
    }

    private static bool HasSignature(ReadOnlySpan<byte> data) => data.Length >= 4 && data[0] == 'P' && data[1] == 'S' && data[2] == 'G' && data[3] == 0x1A;
}
