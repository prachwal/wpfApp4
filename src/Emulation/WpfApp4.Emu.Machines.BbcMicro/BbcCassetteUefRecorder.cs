namespace WpfApp4.Emu.Machines.BbcMicro;

public readonly record struct BbcCassetteFrame(long Start, long End, byte Value, byte Control);
public sealed record BbcCassetteRecordingState(long Cycles, bool Recording, BbcCassetteFrame[] Frames);
public sealed record BbcCassetteTxTimingState(long ShiftRemaining, long HoldingDuration, long ReadyDelay);

/// <summary>Records the logical ACIA stream and carrier time while the cassette motor runs.</summary>
public sealed class BbcCassetteUefRecorder
{
    private readonly List<BbcCassetteFrame> _frames = [];
    private long _cycles;
    public bool IsRecording { get; private set; }
    public bool HasData => _cycles > 0;

    public void Start() { _frames.Clear(); _cycles = 0; IsRecording = true; }
    public void Stop() => IsRecording = false;
    public void Advance(long cycles) { if (IsRecording) _cycles = checked(_cycles + cycles); }

    public void Transmit(byte value, byte control, long delay, long duration)
    {
        if (IsRecording) _frames.Add(new(checked(_cycles + delay), checked(_cycles + delay + duration), value, control));
    }

    public BbcCassetteRecordingState Capture() => new(_cycles, IsRecording, _frames.ToArray());

    public void Restore(BbcCassetteRecordingState? state)
    {
        _frames.Clear();
        _cycles = state?.Cycles ?? 0;
        IsRecording = state?.Recording ?? false;
        if (state is not null) _frames.AddRange(state.Frames);
    }

    public byte[] ToUef()
    {
        using MemoryStream stream = new();
        using BinaryWriter writer = new(stream);
        writer.Write("UEF File!\0"u8);
        writer.Write((byte)0x0a);
        writer.Write((byte)0);
        long position = 0;
        List<byte> data = [];
        byte format = 0x14;
        int baud = 1200;

        void FlushData()
        {
            if (data.Count == 0) return;
            if (format == 0x14)
            {
                writer.Write((ushort)0x0100);
                writer.Write(data.Count);
            }
            else
            {
                int f = (format >> 2) & 7;
                writer.Write((ushort)0x0104);
                writer.Write(data.Count + 3);
                writer.Write((byte)(f < 4 ? 7 : 8));
                writer.Write((byte)(f < 4 || f >= 6 ? (f is 1 or 3 or 7 ? 'O' : 'E') : 'N'));
                writer.Write((byte)(f is 0 or 1 or 4 ? 2 : 1));
            }
            writer.Write(data.ToArray());
            data.Clear();
        }

        void Carrier(long cycles)
        {
            // UEF 0110 counts 1200-baud bit periods. Ignore sub-bit scheduling jitter.
            long count = (cycles * 1200 + BbcMicroBus.ClockHz / 2) / BbcMicroBus.ClockHz;
            while (count > 0)
            {
                ushort part = (ushort)Math.Min(count, ushort.MaxValue);
                writer.Write((ushort)0x0110);
                writer.Write(2);
                writer.Write(part);
                count -= part;
            }
        }

        long end = _cycles;
        foreach (BbcCassetteFrame frame in _frames)
        {
            if (frame.End > _cycles) { end = Math.Min(end, frame.Start); break; }
            long gap = frame.Start - position;
            int frameBaud = (frame.Control & 3) switch { 0 => 19_200, 1 => 1200, 2 => 300, _ => 1200 };
            if (gap >= BbcMicroBus.ClockHz / 2400 || (frame.Control & 0x1c) != format || frameBaud != baud)
            {
                FlushData();
                if (gap >= BbcMicroBus.ClockHz / 2400) Carrier(gap);
            }
            if (frameBaud != baud)
            {
                writer.Write((ushort)0x0117);
                writer.Write(2);
                writer.Write((ushort)frameBaud);
                baud = frameBaud;
            }
            format = (byte)(frame.Control & 0x1c);
            data.Add(frame.Value);
            position = frame.End;
        }
        FlushData();
        if (end > position) Carrier(end - position);
        return stream.ToArray();
    }
}
