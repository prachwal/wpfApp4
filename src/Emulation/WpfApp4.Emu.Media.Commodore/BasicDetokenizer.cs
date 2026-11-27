using System.Text;

namespace WpfApp4.Emu.Media.Commodore;

/// <summary>Listing programu BASIC V2 (C64, VIC-20) z postaci zakodowanej tokenami; bajty w cudzysłowach, po REM i w DATA zostają dosłowne.</summary>
public static class BasicDetokenizer
{
    private static readonly string[] Tokens =
    [
        "END", "FOR", "NEXT", "DATA", "INPUT#", "INPUT", "DIM", "READ", "LET", "GOTO", "RUN", "IF", "RESTORE", "GOSUB", "RETURN", "REM",
        "STOP", "ON", "WAIT", "LOAD", "SAVE", "VERIFY", "DEF", "POKE", "PRINT#", "PRINT", "CONT", "LIST", "CLR", "CMD", "SYS", "OPEN",
        "CLOSE", "GET", "NEW", "TAB(", "TO", "FN", "SPC(", "THEN", "NOT", "STEP", "+", "-", "*", "/", "^", "AND",
        "OR", ">", "=", "<", "SGN", "INT", "ABS", "USR", "FRE", "POS", "SQR", "RND", "LOG", "EXP", "COS", "SIN",
        "TAN", "ATN", "PEEK", "LEN", "STR$", "VAL", "ASC", "CHR$", "LEFT$", "RIGHT$", "MID$", "GO",
    ];

    /// <summary>Czy bajty (po adresie ładowania) wyglądają jak program BASIC: poprawny wskaźnik następnej linii i numer linii.</summary>
    public static bool LooksLikeBasic(ReadOnlySpan<byte> program, int loadAddress)
    {
        if (program.Length < 5) return false;
        var next = program[0] | (program[1] << 8);
        return next == 0 || (next > loadAddress && next <= loadAddress + program.Length + 2);
    }

    /// <param name="program">Bajty programu bez dwubajtowego adresu ładowania.</param>
    public static string Listing(ReadOnlySpan<byte> program)
    {
        var text = new StringBuilder();
        var position = 0;
        for (var guard = 0; position + 4 <= program.Length && guard < 65_536; guard++)
        {
            var next = program[position] | (program[position + 1] << 8);
            if (next == 0) break;
            var line = program[position + 2] | (program[position + 3] << 8);
            text.Append(line).Append(' ');
            position += 4;
            var quoted = false;
            var literal = false; // po REM do końca linii; po DATA do dwukropka
            var isData = false;
            for (; position < program.Length && program[position] != 0; position++)
            {
                var code = program[position];
                if (code == (byte)'"') { quoted = !quoted; text.Append('"'); continue; }
                if (quoted || literal)
                {
                    if (isData && !quoted && code == (byte)':') { literal = false; isData = false; }
                    text.Append(quoted ? Petscii.Text([code]) : Petscii.ToChar(code).ToString());
                    continue;
                }

                if (code >= 0x80 && code - 0x80 < Tokens.Length)
                {
                    text.Append(Tokens[code - 0x80]);
                    if (code == 0x8F) literal = true;                       // REM
                    else if (code == 0x83) { literal = true; isData = true; } // DATA
                }
                else text.Append(Petscii.ToChar(code));
            }

            text.AppendLine();
            position++; // bajt zerowy kończący linię
        }

        return text.ToString();
    }
}
