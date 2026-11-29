using System.Text;
using WpfApp4.Emu.Machines.Pet.Ieee.CbmDos;

namespace WpfApp4.Emu.Machines.Pet.Tests;

public sealed class PetD80ImageTests
{
    [Fact]
    public void Dos_ReadsDirectoryAndPrgDataFromAn8050Image()
    {
        var bytes = new byte[D80Image.FileSize];
        var header = D80Image.TrackSectorToOffset(39, 0);
        WritePetscii(bytes, header + 6, 17, "TEST DISK");
        WritePetscii(bytes, header + 0x18, 5, "ID 2C");

        var directory = D80Image.TrackSectorToOffset(39, 1);
        bytes[directory + 1] = 0xFF;
        bytes[directory + 2] = 0x82;
        bytes[directory + 3] = 1;
        WritePetscii(bytes, directory + 5, 16, "BASIC");
        bytes[directory + 30] = 1;

        byte[] program = [1, 8, 0xA9, 0x00];
        var file = D80Image.TrackSectorToOffset(1, 0);
        bytes[file + 1] = 5;
        program.CopyTo(bytes, file + 2);

        var engine = new CbmDosEngine();
        engine.AttachImage(D80Image.Load(bytes));

        foreach (var name in new[] { "1:BASIC,PRG", "disk/1.BASIC", "BA*" }) Assert.Equal(program, Load(engine, name));
        var listing = Encoding.ASCII.GetString(Load(engine, "$"));
        Assert.Contains("TEST DISK", listing);
        Assert.Contains("ID 2C", listing);
        Assert.Contains("\"BASIC\"", listing);
    }

    [Fact]
    public void Load_RefusesAnotherSize() => Assert.Throws<InvalidDataException>(() => D80Image.Load(new byte[174_848]));

    private static byte[] Load(CbmDosEngine engine, string name)
    {
        engine.OpenName(0);
        foreach (var character in name) engine.ReceiveByte((byte)character);
        engine.EndTransfer();
        engine.SelectChannel(0);
        var loaded = new List<byte>();
        while (engine.TryGetByte(out var value)) loaded.Add(value);
        return [.. loaded];
    }

    private static void WritePetscii(byte[] data, int offset, int length, string value)
    {
        for (var index = 0; index < length; index++)
            data[offset + index] = index < value.Length ? (byte)value[index] : (byte)0xA0;
    }
}
