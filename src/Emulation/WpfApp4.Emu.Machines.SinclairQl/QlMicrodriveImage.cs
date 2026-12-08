namespace WpfApp4.Emu.Machines.SinclairQl;

/// <summary>Validated raw QLAY Microdrive stream; it is not a flat-sector image.</summary>
public sealed class QlMicrodriveImage
{
    public const int StreamLength = 174_930;
    private readonly byte[] _stream;

    private QlMicrodriveImage(byte[] stream) => _stream = stream;

    public ReadOnlyMemory<byte> Stream => _stream;
    public byte[] CopyStream() => _stream.ToArray();
    public byte ReadByte(int position) => _stream[position];
    public void WriteByte(int position, byte value) => _stream[position] = value;

    public static QlMicrodriveImage Parse(ReadOnlySpan<byte> stream)
    {
        if (stream.Length != StreamLength) throw new InvalidDataException($"QLAY .mdv must be exactly {StreamLength} bytes.");
        return new QlMicrodriveImage(stream.ToArray());
    }
}
