using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace WpfApp4.Emu.Devices.Nes;

/// <summary>
/// One reader-and-writer for device state: a device describes its fields once in a <c>SyncState(NesStateIo)</c> method and the same
/// code saves or loads them, so the two directions cannot drift apart. Writing appends to a buffer; reading takes the values back in the
/// same order. Arrays keep their size (the device allocated them), so a load into a differently sized array is an error.
/// A property with a private setter goes through a local: <c>long v = Clock; io.Sync(ref v); Clock = v;</c>.
/// Capture and restore may allocate; the emulation loops never call this.
/// </summary>
public sealed class NesStateIo
{
    private readonly MemoryStream? _writer;
    private readonly byte[]? _data;
    private int _position;

    private NesStateIo(MemoryStream? writer, byte[]? data)
    {
        _writer = writer;
        _data = data;
    }

    /// <summary>True when values are read into the fields, false when the fields are written out.</summary>
    public bool IsReading => _data is not null;

    public static NesStateIo CreateWriter() => new(new MemoryStream(), null);

    public static NesStateIo CreateReader(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return new NesStateIo(null, data);
    }

    /// <summary>The bytes written so far.</summary>
    public byte[] ToArray() => _writer is null ? throw new InvalidOperationException("This is a reader.") : _writer.ToArray();

    /// <summary>Fails when bytes are left over: the data came from something that wrote more than this reader knows.</summary>
    public void EnsureEnd()
    {
        if (_data is not null && _position != _data.Length)
        {
            throw new InvalidDataException("NES state has unread bytes.");
        }
    }

    public void Sync(ref bool value)
    {
        byte b = value ? (byte)1 : (byte)0;
        Sync(ref b);
        value = b != 0;
    }

    public void Sync(ref byte value)
    {
        if (_writer is not null)
        {
            _writer.WriteByte(value);
        }
        else
        {
            value = Take(1)[0];
        }
    }

    public void Sync(ref ushort value)
    {
        Span<byte> bytes = stackalloc byte[2];
        if (_writer is not null)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(bytes, value);
            _writer.Write(bytes);
        }
        else
        {
            value = BinaryPrimitives.ReadUInt16LittleEndian(Take(2));
        }
    }

    public void Sync(ref int value)
    {
        Span<byte> bytes = stackalloc byte[4];
        if (_writer is not null)
        {
            BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
            _writer.Write(bytes);
        }
        else
        {
            value = BinaryPrimitives.ReadInt32LittleEndian(Take(4));
        }
    }

    public void Sync(ref long value)
    {
        Span<byte> bytes = stackalloc byte[8];
        if (_writer is not null)
        {
            BinaryPrimitives.WriteInt64LittleEndian(bytes, value);
            _writer.Write(bytes);
        }
        else
        {
            value = BinaryPrimitives.ReadInt64LittleEndian(Take(8));
        }
    }

    public void Sync(ref ulong value)
    {
        long bits = unchecked((long)value);
        Sync(ref bits);
        value = unchecked((ulong)bits);
    }

    public void Sync(ref float value)
    {
        int bits = BitConverter.SingleToInt32Bits(value);
        Sync(ref bits);
        value = BitConverter.Int32BitsToSingle(bits);
    }

    public void Sync(byte[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        SyncBytes(values);
    }

    public void Sync(uint[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        SyncBytes(MemoryMarshal.AsBytes(values.AsSpan()));
    }

    public void Sync(short[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        SyncBytes(MemoryMarshal.AsBytes(values.AsSpan()));
    }

    public void Sync(long[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        SyncBytes(MemoryMarshal.AsBytes(values.AsSpan()));
    }

    private void SyncBytes(Span<byte> values)
    {
        if (_writer is not null)
        {
            _writer.Write(values);
        }
        else
        {
            Take(values.Length).CopyTo(values);
        }
    }

    private ReadOnlySpan<byte> Take(int count)
    {
        if (_data!.Length - _position < count)
        {
            throw new InvalidDataException("NES state is truncated.");
        }

        var span = new ReadOnlySpan<byte>(_data, _position, count);
        _position += count;
        return span;
    }
}
