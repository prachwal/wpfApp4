namespace WpfApp4.Emu.Machines.X68000;

/// <summary>Limited ASCII-to-physical-key mapping for the X68000 keyboard HLE.</summary>
internal static class X68000Keyboard
{
    public static bool TryEncode(string text, out byte[] bytes)
    {
        List<byte> result = new(text.Length * 4);
        for (int i = 0; i < text.Length; i++)
        {
            char character = text[i];
            if (character == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
            bool shifted = character is >= 'A' and <= 'Z';
            char key = shifted ? char.ToLowerInvariant(character) : character;
            if (!TryGetCode(key, out byte code)) { bytes = []; return false; }
            if (shifted) result.Add(0x70);
            result.Add(code);
            result.Add((byte)(code | 0x80));
            if (shifted) result.Add(0xF0);
        }
        bytes = [.. result];
        return true;
    }

    private static bool TryGetCode(char character, out byte code)
    {
        if (character is >= '1' and <= '6') { code = (byte)(0x02 + character - '1'); return true; }
        if (character is >= '7' and <= '9') { code = (byte)(0x08 + character - '7'); return true; }
        if (character == '0') { code = 0x0B; return true; }
        code = character switch
        {
            'q' => 0x11, 'w' => 0x12, 'e' => 0x13, 'r' => 0x14, 't' => 0x15, 'y' => 0x16, 'u' => 0x17,
            'i' => 0x18, 'o' => 0x19, 'p' => 0x1A,
            'a' => 0x1E, 's' => 0x1F, 'd' => 0x20, 'f' => 0x21, 'g' => 0x22, 'h' => 0x23, 'j' => 0x24, 'k' => 0x25, 'l' => 0x26,
            'z' => 0x2C, 'x' => 0x2D, 'c' => 0x2E, 'v' => 0x2F, 'b' => 0x30, 'n' => 0x31, 'm' => 0x32,
            _ => 0xFF
        };
        if (code != 0xFF) return true;
        code = character switch { ' ' => 0x35, '\r' or '\n' => 0x1D, '\b' => 0x07, _ => 0xFF };
        return code != 0xFF;
    }
}
