namespace WpfApp4.Emu.Devices.Printers;

public interface IPrintInputFilter
{
    byte[] Process(ReadOnlySpan<byte> input);
}

public sealed class IdentityFilter : IPrintInputFilter
{
    public byte[] Process(ReadOnlySpan<byte> input) => input.ToArray();
}

/// <summary>Expands bare CR line endings and suppresses an LF paired with a CR, even across chunks.</summary>
public sealed class LineEndingFilter : IPrintInputFilter
{
    private bool _previousWasCarriageReturn;

    public byte[] Process(ReadOnlySpan<byte> input)
    {
        var output = new List<byte>(input.Length * 2);
        foreach (byte value in input)
        {
            if (value == 0x0A && _previousWasCarriageReturn)
            {
                _previousWasCarriageReturn = false;
                continue;
            }
            output.Add(value);
            if (value == 0x0D) output.Add(0x0A);
            _previousWasCarriageReturn = value == 0x0D;
        }
        return [.. output];
    }
}

/// <summary>Converts Atari ATASCII text to the ASCII controls understood by printer interpreters.</summary>
public sealed class AtasciiFilter : IPrintInputFilter
{
    public byte[] Process(ReadOnlySpan<byte> input)
    {
        var output = new byte[input.Length * 2];
        int count = 0;
        foreach (byte value in input)
        {
            if (value == 0x9B)
            {
                output[count++] = 0x0D;
                output[count++] = 0x0A;
                continue;
            }
            byte code = (byte)(value & 0x7F); // inverse video uses the high bit; paper has no inverse mode
            switch (code)
            {
                case 0x7D: output[count++] = 0x0C; break; // clear screen -> form feed
                case 0x7E: output[count++] = 0x08; break; // backspace
                case 0x7F: output[count++] = 0x09; break; // tab
                case >= 0x60 and <= 0x7C: output[count++] = (byte)'?'; break; // ATASCII graphics
                default: output[count++] = code; break;
            }
        }
        return output[..count];
    }
}
