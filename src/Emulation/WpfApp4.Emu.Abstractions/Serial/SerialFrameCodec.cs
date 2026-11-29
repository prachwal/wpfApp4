using System.Numerics;

namespace WpfApp4.Emu.Abstractions.Serial;

/// <summary>
/// One asynchronous frame as levels on the wire (true = mark). ponytail: every frame is judged on its own, so a wrong
/// baud rate does not drift into the following frames; a continuous waveform would be needed for that.
/// </summary>
public static class SerialFrameCodec
{
    public static bool[] Encode(byte value, SerialLineSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var parityBits = settings.Parity == SerialParity.None ? 0 : 1;
        var bits = new bool[1 + settings.DataBits + parityBits + settings.StopBits];
        for (var i = 0; i < settings.DataBits; i++) bits[1 + i] = (value >> i & 1) != 0;
        if (parityBits == 1) bits[1 + settings.DataBits] = ParityBit(value & Mask(settings), settings.Parity);
        for (var i = bits.Length - settings.StopBits; i < bits.Length; i++) bits[i] = true;
        return bits;
    }

    /// <summary>What a receiver set to <paramref name="to"/> reads when a sender set to <paramref name="from"/> sends the value.</summary>
    /// <remarks>
    /// When the middle of the receiver's start cell already reads mark, a real UART would treat it as a false start, drop
    /// the frame and wait for another edge. This per-frame model does not do that: it returns the byte with a framing error.
    /// </remarks>
    public static SerialByte Transfer(byte value, SerialLineSettings from, SerialLineSettings to)
    {
        ArgumentNullException.ThrowIfNull(to);
        // The record constructor does not check the baud rate; a zero would divide by zero below.
        ArgumentOutOfRangeException.ThrowIfLessThan(from.Baud, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(to.Baud, 1);
        var wire = Encode(value, from);

        // The receiver samples the middle of its own bit cells, measured from the start edge. After the frame the line idles at mark.
        bool Sample(int bit)
        {
            var index = (long)(2 * bit + 1) * from.Baud / (2L * to.Baud);
            return index >= wire.Length || wire[index];
        }

        var framing = Sample(0);
        var data = 0;
        for (var i = 0; i < to.DataBits; i++)
        {
            if (Sample(1 + i)) data |= 1 << i;
        }

        var next = 1 + to.DataBits;
        var parityError = false;
        if (to.Parity != SerialParity.None)
        {
            parityError = Sample(next) != ParityBit(data, to.Parity);
            next++;
        }

        framing |= !Sample(next);
        return new SerialByte((byte)data, framing, parityError);
    }

    internal static int Mask(SerialLineSettings settings) => (1 << settings.DataBits) - 1;

    internal static bool ParityBit(int data, SerialParity parity) => parity switch
    {
        SerialParity.Even => (BitOperations.PopCount((uint)data) & 1) == 1,
        SerialParity.Odd => (BitOperations.PopCount((uint)data) & 1) == 0,
        SerialParity.Mark => true,
        _ => false,
    };
}
