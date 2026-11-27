using WpfApp4.Emu.Devices.Crtc;

namespace WpfApp4.Emu.Machines.Cpc;

/// <summary>
/// Tekst ekranu CPC (OCR) dla <c>emu_screen</c> i testów: komórki 8×8 z RAM ekranu (kolumny 20/40/80 wg trybu, wiersze = R6),
/// tło = najczęstsze pióro w komórce, bitmapa „≠ tła” porównana z fontem firmware (ROM 0x3800) i jego negatywem (kursor).
/// Brak dopasowania → '?', pusta komórka → spacja. Tekst po <c>SYMBOL</c> albo grafika dają '?'.
/// </summary>
public sealed class CpcScreenText
{
    private readonly Dictionary<ulong, byte> _glyphs = [];

    public CpcScreenText(ReadOnlySpan<byte> font)
    {
        for (var code = 0x20; code < 0x7F; code++)
            _glyphs.TryAdd(BitConverter.ToUInt64(font.Slice(code * 8, 8)), (byte)code);
    }

    public static int BytesPerCharacter(int mode) => mode switch { 2 => 1, 1 => 2, _ => 4 };

    // Przed zaprogramowaniem CRTC przez firmware (R1/R6 = 0) – wymiary standardowego ekranu.
    public static int Columns(Crtc6545 crtc, int mode) => Math.Max(1, (crtc.DisplayedColumns is 0 ? 40 : crtc.DisplayedColumns) * 2 / BytesPerCharacter(mode));

    public static int Rows(Crtc6545 crtc) => crtc.DisplayedRows is 0 ? 25 : crtc.DisplayedRows;

    /// <summary>Wypełnia <paramref name="destination"/> (kolumny × wiersze) kodami ASCII rozpoznanych znaków.</summary>
    public void Read(CpcMemory memory, Crtc6545 crtc, int mode, Span<byte> destination)
    {
        var columns = Columns(crtc, mode);
        var bytesPerCharacter = BytesPerCharacter(mode);
        var r1 = crtc.DisplayedColumns is 0 ? 40 : crtc.DisplayedColumns;
        Span<byte> pens = stackalloc byte[64];
        Span<byte> decoded = stackalloc byte[8];
        Span<int> histogram = stackalloc int[16];
        for (var cell = 0; cell < destination.Length; cell++)
        {
            var row = cell / columns;
            var firstByte = cell % columns * bytesPerCharacter;
            for (var raster = 0; raster < 8; raster++)
            {
                var pen = 0;
                for (var k = 0; k < bytesPerCharacter; k++)
                {
                    var offset = firstByte + k;
                    var ma = (ushort)(crtc.StartAddress + row * r1 + offset / 2);
                    var count = CpcGateArray.DecodeByte(memory.ReadVideo(CpcGateArray.VideoAddress(ma, raster, offset & 1)), mode, decoded);
                    decoded[..count].CopyTo(pens.Slice(raster * 8 + pen));
                    pen += count;
                }
            }
            destination[cell] = Recognize(pens, histogram);
        }
    }

    private byte Recognize(ReadOnlySpan<byte> pens, Span<int> histogram)
    {
        histogram.Clear();
        foreach (var pen in pens) histogram[pen & 15]++;
        var background = 0;
        for (var pen = 1; pen < 16; pen++)
            if (histogram[pen] > histogram[background]) background = pen;

        ulong bitmap = 0;
        for (var raster = 0; raster < 8; raster++)
        {
            byte line = 0;
            for (var x = 0; x < 8; x++)
                if (pens[raster * 8 + x] != background) line |= (byte)(0x80 >> x);
            bitmap |= (ulong)line << (raster * 8);
        }

        if (bitmap == 0) return (byte)' ';
        if (_glyphs.TryGetValue(bitmap, out var code) || _glyphs.TryGetValue(~bitmap, out code)) return code;
        return (byte)'?';
    }
}
