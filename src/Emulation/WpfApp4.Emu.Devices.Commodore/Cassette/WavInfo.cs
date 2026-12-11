using System.IO;
using System.Text;

namespace WpfApp4.Emu.Devices.Cassette;

/// <summary>Nagłówek pliku WAV (PCM 8/16 bit): wystarcza do obliczenia długości kasety i odczytu próbek.</summary>
public sealed record WavInfo(int SampleRate, int Channels, int BitsPerSample, long DataOffset, long DataLength)
{
    public int FrameSize => Channels * BitsPerSample / 8;
    public long Frames => DataLength / FrameSize;
    public TimeSpan Duration => TimeSpan.FromSeconds((double)Frames / SampleRate);

    public static WavInfo Read(Stream stream)
    {
        using var reader = new BinaryReader(stream, Encoding.ASCII, leaveOpen: true);
        if (stream.Length < 12 || new string(reader.ReadChars(4)) != "RIFF") throw new InvalidDataException("To nie jest plik WAV (brak nagłówka RIFF).");
        reader.ReadUInt32();
        if (new string(reader.ReadChars(4)) != "WAVE") throw new InvalidDataException("To nie jest plik WAV (brak znacznika WAVE).");
        int rate = 0, channels = 0, bits = 0;
        while (stream.Position + 8 <= stream.Length)
        {
            var id = new string(reader.ReadChars(4));
            var size = reader.ReadUInt32();
            var next = stream.Position + size + (size & 1);
            if (id == "fmt ")
            {
                var format = reader.ReadUInt16();
                channels = reader.ReadUInt16();
                rate = reader.ReadInt32();
                reader.ReadUInt32();
                reader.ReadUInt16();
                bits = reader.ReadUInt16();
                if (format != 1 && format != 0xFFFE) throw new InvalidDataException($"Nieobsługiwany format WAV (kod {format}); potrzebny PCM.");
                if (bits is not (8 or 16) || channels is < 1 or > 2 || rate <= 0) throw new InvalidDataException($"Nieobsługiwany WAV: {bits} bit, {channels} kan., {rate} Hz (potrzebny PCM 8 lub 16 bit, mono/stereo).");
            }
            else if (id == "data")
            {
                if (rate == 0) throw new InvalidDataException("Uszkodzony WAV: blok danych przed blokiem fmt.");
                var length = Math.Min(size, (uint)Math.Max(0, stream.Length - stream.Position));
                return new WavInfo(rate, channels, bits, stream.Position, length);
            }
            stream.Position = next;
        }
        throw new InvalidDataException("Uszkodzony WAV: brak bloku danych.");
    }

    /// <summary>Nagłówek pustego WAV 8-bit mono (zapis kasety).</summary>
    public static byte[] EmptyHeader(int sampleRate)
    {
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer, Encoding.ASCII);
        writer.Write("RIFF"u8); writer.Write(36); writer.Write("WAVE"u8);
        writer.Write("fmt "u8); writer.Write(16); writer.Write((short)1); writer.Write((short)1);
        writer.Write(sampleRate); writer.Write(sampleRate); writer.Write((short)1); writer.Write((short)8);
        writer.Write("data"u8); writer.Write(0);
        return buffer.ToArray();
    }
}
