namespace WpfApp4.Emu.Machines.C64;

/// <summary>What the host on the other end of the connection speaks.</summary>
public enum C64HostEncoding
{
    /// <summary>Plain ASCII (shells, the loopback host): translated both ways.</summary>
    Ascii,

    /// <summary>Native PETSCII (C64 BBSes): bytes pass through untouched.</summary>
    Petscii
}

/// <summary>
/// Two-way ASCII ⇄ PETSCII adapter. Host → screen: <see cref="Decode"/> (stateful: CRLF collapse, ANSI sequences);
/// keyboard → host: <see cref="Encode"/>. Case convention follows the C64 keys: ASCII 'a' = PETSCII 0x41, 'A' = 0xC1.
/// </summary>
public sealed class PetsciiAsciiAdapter
{
    private enum State { Text, Escape, Csi }

    private State _state;
    private bool _lastWasCr;
    private int _csiParam;
    private bool _csiHasParam;

    /// <summary>ASCII bytes from the host → PETSCII bytes for the screen.</summary>
    public byte[] Decode(ReadOnlySpan<byte> ascii)
    {
        var output = new List<byte>(ascii.Length);
        foreach (var b in ascii)
        {
            switch (_state)
            {
                case State.Escape:
                    _state = b == '[' ? State.Csi : State.Text;
                    _csiParam = 0;
                    _csiHasParam = false;
                    continue;
                case State.Csi:
                    if (b is >= (byte)'0' and <= (byte)'9') { _csiParam = _csiParam * 10 + (b - '0'); _csiHasParam = true; }
                    else if (b is >= 0x40 and <= 0x7E)
                    {
                        _state = State.Text;
                        AppendCsi(output, (char)b);
                    }

                    continue;
            }

            if (b == 0x1B) { _state = State.Escape; continue; }
            if (b == '\n') { if (!_lastWasCr) output.Add(0x0D); _lastWasCr = false; continue; }
            _lastWasCr = b == '\r';
            var petscii = DecodeByte(b);
            if (petscii >= 0) output.Add((byte)petscii);
        }

        return [.. output];
    }

    /// <summary>PETSCII bytes produced by the keyboard → ASCII for the host; keys with no ASCII meaning (graphics, colours) are dropped.</summary>
    public static byte[] Encode(ReadOnlySpan<byte> petscii)
    {
        var output = new List<byte>(petscii.Length);
        foreach (var b in petscii)
        {
            switch (b)
            {
                case 0x0D: output.Add(0x0D); break;
                case 0x14: output.Add(0x7F); break;                  // DEL
                case 0x03: output.Add(0x03); break;                  // RUN/STOP → Ctrl+C
                case 0x11: output.AddRange("\u001b[B"u8); break;
                case 0x91: output.AddRange("\u001b[A"u8); break;
                case 0x1D: output.AddRange("\u001b[C"u8); break;
                case 0x9D: output.AddRange("\u001b[D"u8); break;
                case 0x13: output.AddRange("\u001b[H"u8); break;     // HOME
                case 0x93: output.AddRange("\u001b[19~"u8); break;   // CLR (Shift+HOME)
                case 0x94: output.AddRange("\u001b[20~"u8); break;   // INST (Shift+DEL)
                // F1-F8 C64 (0x85-0x8C: F1 F3 F5 F7 F2 F4 F6 F8) jako ESC [ n ~, n = 11..18 w kolejnosci F1..F8
                case >= 0x85 and <= 0x8C: output.AddRange(System.Text.Encoding.ASCII.GetBytes($"\u001b[{11 + FunctionKeyIndex(b)}~")); break;
                case 0x5C: output.Add((byte)'\\'); break;
                case 0x5F: output.Add((byte)'_'); break;
                case 0x5E: output.Add((byte)'^'); break;
                case >= 0x41 and <= 0x5A: output.Add((byte)(b - 0x41 + 'a')); break;
                case >= 0xC1 and <= 0xDA: output.Add((byte)(b - 0xC1 + 'A')); break;
                case >= 0x20 and <= 0x40: output.Add(b); break;
                case 0x5B or 0x5D: output.Add(b); break;
            }
        }

        return [.. output];
    }

    // 0x85..0x88 = F1 F3 F5 F7 (indeksy 0,2,4,6), 0x89..0x8C = F2 F4 F6 F8 (indeksy 1,3,5,7)
    private static int FunctionKeyIndex(byte b) => b <= 0x88 ? (b - 0x85) * 2 : ((b - 0x89) * 2) + 1;

    private static int DecodeByte(byte b) => b switch
    {
        0x0D => 0x0D,
        0x08 or 0x7F => 0x14,                                   // BS/DEL → C64 DEL
        0x09 => 0x20,
        0x07 or 0x00 => -1,
        >= (byte)'a' and <= (byte)'z' => b - 'a' + 0x41,
        >= (byte)'A' and <= (byte)'Z' => b - 'A' + 0xC1,
        (byte)'_' => 0x5F,                                       // ←
        (byte)'^' => 0x5E,                                       // ↑
        >= 0x20 and <= 0x40 or 0x5B or 0x5C or 0x5D => b,
        _ => -1                                                  // controls, `{|}~` and 8-bit: no C64 equivalent
    };

    private void AppendCsi(List<byte> output, char final)
    {
        var n = _csiHasParam ? Math.Max(_csiParam, 1) : 1;
        switch (final)
        {
            case 'H' or 'f': output.Add(0x13); break;
            case 'J' when _csiParam == 2: output.Add(0x93); break;
            case 'A': output.AddRange(Enumerable.Repeat((byte)0x91, n)); break;
            case 'B': output.AddRange(Enumerable.Repeat((byte)0x11, n)); break;
            case 'C': output.AddRange(Enumerable.Repeat((byte)0x1D, n)); break;
            case 'D': output.AddRange(Enumerable.Repeat((byte)0x9D, n)); break;
        }
    }
}
