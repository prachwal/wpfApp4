using WpfApp4.Emu.Devices.Crtc;
using WpfApp4.Emu.Machines.Cpc;

namespace WpfApp4.Emu.ChipDemos.Picture.Modes;

/// <summary>
/// Gate Array CPC w trybie 0 (160×200, 16 piór), 1 (320×200, 4 pióra) albo 2 (640×200, 2 pióra). Paleta: 27 unikalnych barw <see cref="CpcGateArray.HardwareColors"/>;
/// pióra wybierane raz dla całego obrazu (jedna komórka = cały obraz). Ramka 768×272: okno 640×200 od (64, 36), piksel trybu zajmuje 4, 2 albo 1 punkt ramki w poziomie.
/// Kodowanie bajtu odwraca <see cref="CpcGateArray.DecodeByte"/>; adres bajtu z <see cref="CpcGateArray.VideoAddress"/> przy CRTC 40 znaków × 25 wierszy od $3000 (R12/R13).
/// </summary>
public sealed class CpcPictureMode(int mode) : PictureMode
{
    private const int TicksPerLine = 64, LinesPerFrame = 312;

    // Unikalne kody sprzętowe: pierwsze wystąpienie każdej barwy (5 kodów to duplikaty, patrz CpcGateArray.HardwareColors).
    private static readonly int[] Hardware = Enumerable.Range(0, 32)
        .Where(static index => Array.IndexOf(CpcGateArray.HardwareColors, CpcGateArray.HardwareColors[index]) == index).ToArray();

    private readonly int _pens = mode switch { 0 => 16, 1 => 4, _ => 2 };
    private readonly int _pixelsPerByte = mode switch { 0 => 2, 1 => 4, _ => 8 };

    public override string Id => $"mode{mode}";
    public override string Title => $"CPC tryb {mode} {Width}×200, {_pens} pióra z 27 barw";
    public override int Width => mode switch { 0 => 160, 1 => 320, _ => 640 };
    public override int Height => 200;
    public override double PixelAspect => (4.0 / 3.0) / (Width / 200.0);

    public override PictureRender Render(PictureImage fitted, Dither dither)
    {
        var palette = CpcGateArray.HardwareColors;
        var chosen = Quantizer.ChooseCellColors(fitted, palette, Width, Height, _pens, Hardware, [])[0];
        var indices = Quantizer.Map(fitted, palette, dither, Width, Height, [chosen]);

        var memory = new CpcMemory(new byte[0x8000], 64);
        var crtc = new Crtc6545();
        var gateArray = new CpcGateArray(crtc, memory);
        ProgramFirmwareCrtc(crtc);
        gateArray.Write((byte)(0x80 | mode));
        for (var pen = 0; pen < _pens; pen++)
        {
            gateArray.Write((byte)pen);
            gateArray.Write((byte)(0x40 | chosen[pen]));
        }

        var codes = new Dictionary<int, byte>();
        Span<byte> decoded = stackalloc byte[8];
        for (var value = 0; value < 256; value++)
        {
            var count = CpcGateArray.DecodeByte((byte)value, mode, decoded);
            codes.TryAdd(Key(decoded[..count]), (byte)value);
        }

        var bytesPerLine = Width / _pixelsPerByte;
        Span<byte> group = stackalloc byte[8];
        for (var y = 0; y < Height; y++)
        for (var k = 0; k < bytesPerLine; k++)
        {
            for (var p = 0; p < _pixelsPerByte; p++)
                group[p] = (byte)Array.IndexOf(chosen, indices[y * Width + k * _pixelsPerByte + p]);
            var address = CpcGateArray.VideoAddress((ushort)(0x3000 + (y >> 3) * 40 + (k >> 1)), y & 7, k & 1);
            memory.Write(address, codes[Key(group[.._pixelsPerByte])]);
        }

        for (var tick = 0; tick < 3 * LinesPerFrame * TicksPerLine; tick++) gateArray.Tick();
        var frame = new uint[CpcGateArray.FrameWidth * CpcGateArray.FrameHeight];
        gateArray.CopyFrameTo(frame);

        var expected = indices.Select(index => palette[index]).ToArray();
        return new PictureRender(new DemoFrame(CpcGateArray.FrameWidth, CpcGateArray.FrameHeight, frame, 0),
            OriginX: 64, OriginY: 36, ScaleX: 640 / Width, ScaleY: 1, Width, Height, expected);
    }

    private static int Key(ReadOnlySpan<byte> pens)
    {
        var key = 0;
        foreach (var pen in pens) key = (key * 16) + pen;
        return key;
    }

    // Firmware CPC: 40 znaków × 25 wierszy, adres ekranu $C000 (R12/R13 = $3000), R9 = 7.
    internal static void ProgramFirmwareCrtc(Crtc6545 crtc)
    {
        byte[] values = [63, 40, 46, 0x8E, 38, 0, 25, 30, 0, 7];
        for (var register = 0; register < values.Length; register++)
        {
            crtc.Write(0, (byte)register);
            crtc.Write(1, values[register]);
        }
        crtc.Write(0, 12); crtc.Write(1, 0x30);
        crtc.Write(0, 13); crtc.Write(1, 0);
    }
}
