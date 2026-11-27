using WpfApp4.Emu.Devices.Ay;
using WpfApp4.Emu.Music.Contracts;

namespace WpfApp4.Emu.Music.Ay;

/// <summary>
/// Format VTX (Vortex): nagłówek „ay”/„ym” z zegarem, częstotliwością klatek, pętlą i napisami, potem strumień rejestrów R0…R13
/// z przeplotem, spakowany surowym LH5.
/// </summary>
public sealed class VtxFormat : IMusicFormat
{
    private static readonly string[] StereoNames = ["mono", "ABC", "ACB", "BAC", "BCA", "CAB", "CBA"];

    public string Name => "VTX";

    public MusicChip Chip => MusicChip.Ay;

    public IReadOnlyList<string> Extensions { get; } = [".vtx"];

    public bool Probe(ReadOnlySpan<byte> data, string fileName)
    {
        if (data.Length < 16 || !IsChipId(data[0], data[1])) return false;
        if ((fileName ?? "").EndsWith(".vtx", StringComparison.OrdinalIgnoreCase)) return true;
        var size = BitConverter.ToInt32(data[12..16]);
        return data[2] < StereoNames.Length && data[9] is > 0 and <= 200 && size > 0 && size % 14 == 0;
    }

    public IMusicPlayer Load(byte[] data, string fileName)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length < 16 || !IsChipId(data[0], data[1])) throw new MusicFormatException("To nie jest plik VTX (brak sygnatury „ay”/„ym”).");
        var reader = new AyFileReader(data, "Plik VTX jest ucięty.") { Position = 2 };
        var ym = (data[0] | 0x20) == 'y';
        var stereo = reader.Byte();
        var loop = reader.UInt16LittleEndian();
        var clock = reader.UInt32LittleEndian();
        var rate = reader.Byte();
        var year = reader.UInt16LittleEndian();
        var size = reader.UInt32LittleEndian();
        var title = reader.Asciiz();
        var author = reader.Asciiz();
        var source = reader.Asciiz();
        var tracker = reader.Asciiz();
        var comment = reader.Asciiz();
        if (size == 0 || size % 14 != 0 || size > 64 << 20) throw new MusicFormatException($"Plik VTX ma błędny rozmiar danych ({size} B).");
        if (clock is <= 0 or > 10_000_000) throw new MusicFormatException($"Plik VTX ma błędny zegar układu ({clock} Hz).");
        if (rate == 0) rate = 50;
        var registers = LhaDecoder.DecodeLh5(reader.Bytes(reader.Remaining), (int)size);
        var frames = (int)(size / 14);
        var details = $"{(ym ? "YM2149" : "AY-3-8910")}, {clock} Hz, {rate} Hz, {frames} klatek, pętla od {loop}, stereo {(stereo < StereoNames.Length ? StereoNames[stereo] : stereo.ToString(System.Globalization.CultureInfo.InvariantCulture))}"
            + (tracker.Length > 0 ? $", {tracker}" : "") + (source.Length > 0 ? $", źródło: {source}" : "");
        var info = new MusicInfo(title, author, year > 0 ? year.ToString(System.Globalization.CultureInfo.InvariantCulture) : "", ym ? "VTX (YM)" : "VTX (AY)", MusicChip.Ay, 1, 1,
            TimeSpan.FromSeconds(frames / (double)rate), comment, details);
        var stream = new AyRecordedFrames(AyRecordedFrames.Split(registers, frames, 14, interleaved: true), loop, (int)clock, rate);
        return new AyFramePlayer(info, stream, ym ? AyVariant.Ym2149 : AyVariant.Ay38910);
    }

    private static bool IsChipId(byte first, byte second) => (first | 0x20, second | 0x20) is ('a', 'y') or ('y', 'm');
}
