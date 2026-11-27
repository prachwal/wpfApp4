using System.Buffers.Binary;
using System.Text;
using WpfApp4.Emu.Music.Contracts;

namespace WpfApp4.Emu.Music.Ay;

/// <summary>
/// Strumień zapisanych klatek rejestrów (YM, VTX, PSG): każda klatka ma ≥ 14 bajtów R0…R13 (R13 = 0xFF — bez zapisu kształtu obwiedni).
/// Po ostatniej klatce wraca na <c>loopFrame</c>; ujemny <c>loopFrame</c> = utwór bez pętli (kończy się).
/// </summary>
public sealed class AyRecordedFrames : IAyFrameSource
{
    private readonly byte[][] _frames;
    private readonly int _loopFrame;
    private int _next;

    public AyRecordedFrames(byte[][] frames, int loopFrame, int clockHz, double frameRateHz)
    {
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(clockHz);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frameRateHz);
        _frames = frames;
        _loopFrame = loopFrame < frames.Length ? loopFrame : 0;
        ClockHz = clockHz;
        FrameRateHz = frameRateHz;
    }

    public double FrameRateHz { get; }

    public int ClockHz { get; }

    /// <summary>Indeks klatki zwróconej ostatnio przez <see cref="NextFrame"/> (−1 przed pierwszą).</summary>
    public int CurrentFrame { get; private set; } = -1;

    public bool NextFrame(Span<byte> registers)
    {
        if (_frames.Length == 0) return false;
        if (_next >= _frames.Length)
        {
            if (_loopFrame < 0) return false;
            _next = _loopFrame;
        }

        CurrentFrame = _next;
        _frames[_next++].AsSpan(0, 14).CopyTo(registers);
        return true;
    }

    public void Restart()
    {
        _next = 0;
        CurrentFrame = -1;
    }

    /// <summary>Rozkłada <paramref name="count"/> klatek po <paramref name="registers"/> bajtów: z przeplotem (najpierw wszystkie R0, potem R1…) albo klatka po klatce.</summary>
    internal static byte[][] Split(ReadOnlySpan<byte> data, int count, int registers, bool interleaved)
    {
        var frames = new byte[count][];
        for (var frame = 0; frame < count; frame++)
        {
            var values = frames[frame] = new byte[registers];
            for (var register = 0; register < registers; register++)
                values[register] = interleaved ? data[register * count + frame] : data[frame * registers + register];
        }

        return frames;
    }
}

/// <summary>Bezpieczny odczyt pól nagłówków plików muzycznych: wyjście poza dane = <see cref="MusicFormatException"/> z podanym komunikatem.</summary>
internal ref struct AyFileReader(ReadOnlySpan<byte> data, string truncatedMessage)
{
    private readonly ReadOnlySpan<byte> _data = data;

    public int Position { get; set; }

    public readonly int Remaining => _data.Length - Position;

    public ReadOnlySpan<byte> Bytes(int count)
    {
        if (count < 0 || count > Remaining) throw new MusicFormatException(truncatedMessage);
        var slice = _data.Slice(Position, count);
        Position += count;
        return slice;
    }

    public byte Byte() => Bytes(1)[0];

    public int UInt16BigEndian() => BinaryPrimitives.ReadUInt16BigEndian(Bytes(2));

    public int UInt16LittleEndian() => BinaryPrimitives.ReadUInt16LittleEndian(Bytes(2));

    public long UInt32BigEndian() => BinaryPrimitives.ReadUInt32BigEndian(Bytes(4));

    public long UInt32LittleEndian() => BinaryPrimitives.ReadUInt32LittleEndian(Bytes(4));

    /// <summary>Napis zakończony zerem (Latin-1); bez zera — do końca danych.</summary>
    public string Asciiz()
    {
        var rest = _data[Position..];
        var length = rest.IndexOf((byte)0);
        if (length < 0) length = rest.Length;
        Position += Math.Min(rest.Length, length + 1);
        return Encoding.Latin1.GetString(rest[..length]).Trim();
    }
}
