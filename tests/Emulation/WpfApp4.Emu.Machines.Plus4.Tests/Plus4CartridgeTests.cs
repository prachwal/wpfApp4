using System.Buffers.Binary;
using System.Text;
using WpfApp4.Emu.Machines.Plus4;

namespace WpfApp4.Emu.Machines.Plus4.Tests;

public sealed class Plus4CartridgeTests
{
    [Fact]
    public void Crt_ParsesHeaderAndMultipleChipPackets()
    {
        var image = Plus4CrtFile.Parse(CreateCrt(2, "MAGIC TEST",
            (0, 0, 0x8000, new byte[] { 0x12, 0x34 }),
            (2, 1, 0xC000, new byte[] { 0x56, 0x78, 0x9A })));

        Assert.Equal(2, image.HardwareType);
        Assert.Equal("MAGIC TEST", image.Name);
        Assert.Collection(image.Chips,
            chip =>
            {
                Assert.Equal((ushort)0, chip.Type);
                Assert.Equal((ushort)0, chip.Bank);
                Assert.Equal((ushort)0x8000, chip.LoadAddress);
                Assert.Equal(new byte[] { 0x12, 0x34 }, chip.Data);
            },
            chip =>
            {
                Assert.Equal((ushort)2, chip.Type);
                Assert.Equal((ushort)1, chip.Bank);
                Assert.Equal((ushort)0xC000, chip.LoadAddress);
                Assert.Equal(new byte[] { 0x56, 0x78, 0x9A }, chip.Data);
            });
    }

    [Fact]
    public void Crt_RejectsWrongSignatureAndTruncatedChipPacket()
    {
        var valid = CreateCrt(0, "TEST", (0, 0, 0x8000, new byte[] { 0xEA }));
        var wrongSignature = valid.ToArray();
        wrongSignature[0] = (byte)'X';
        Assert.Throws<InvalidDataException>(() => Plus4CrtFile.Parse(wrongSignature));

        var truncatedChip = valid[..^1];
        Assert.Throws<InvalidDataException>(() => Plus4CrtFile.Parse(truncatedChip));
    }

    [Fact]
    public void GenericCrt_MapsC1AndC2LowAndHighWindows()
    {
        var cartridge = LoadCrt(CreateCrt(0, "GENERIC",
            (0, 0, 0x8000, Enumerable.Repeat((byte)0x11, 0x1000).ToArray()),
            (0, 0, 0xC000, Enumerable.Repeat((byte)0x22, 0x2000).ToArray()),
            (0, 1, 0x8000, Enumerable.Repeat((byte)0x33, 0x4000).ToArray()),
            (0, 1, 0xC000, Enumerable.Repeat((byte)0x44, 0x4000).ToArray())));

        Assert.Equal((byte)0x11, cartridge.Read(2, 0x8000));
        Assert.Equal((byte)0x11, cartridge.Read(2, 0x9000));
        Assert.Equal((byte)0x22, cartridge.Read(2, 0xC000));
        Assert.Equal((byte)0x33, cartridge.Read(3, 0x8000));
        Assert.Equal((byte)0x44, cartridge.Read(3, 0xC000));
    }

    [Fact]
    public void MagicCrt_SwitchesBankAtFdfe()
    {
        var chips = Enumerable.Range(0, 8).Select(bank => ((ushort)0, (ushort)bank, (ushort)0x8000, Enumerable.Repeat((byte)(bank + 1), 0x4000).ToArray())).ToArray();
        var cartridge = LoadCrt(CreateCrt(1, "MAGIC", chips));

        Assert.Equal((byte)1, cartridge.Read(2, 0x8000));
        Assert.False(cartridge.WriteRegister(0xFDFD, 3));
        Assert.True(cartridge.WriteRegister(0xFDFE, 3));
        Assert.Equal((byte)4, cartridge.Read(2, 0x8000));
        cartridge.Reset();
        Assert.Equal((byte)1, cartridge.Read(2, 0x8000));
    }

    [Fact]
    public void MultiCrt_SwitchesLowAndHighWindowsAtFda0()
    {
        var chips = Enumerable.Range(0, 64)
            .SelectMany(bank => new[]
            {
                ((ushort)0, (ushort)bank, (ushort)0x8000, Enumerable.Repeat((byte)(bank + 1), 0x4000).ToArray()),
                ((ushort)0, (ushort)bank, (ushort)0xC000, Enumerable.Repeat((byte)(bank + 0x41), 0x4000).ToArray())
            }).ToArray();
        var cartridge = LoadCrt(CreateCrt(2, "MULTI", chips));

        Assert.Equal((byte)1, cartridge.Read(2, 0x8000));
        Assert.Equal((byte)0x41, cartridge.Read(2, 0xC000));
        Assert.True(cartridge.WriteRegister(0xFDA0, 7));
        Assert.Equal((byte)8, cartridge.Read(2, 0x8000));
        Assert.Equal((byte)0x48, cartridge.Read(2, 0xC000));
    }

    [Fact]
    public void JacintCrt_SwitchesBankAtFe00()
    {
        var chips = Enumerable.Range(0, 64)
            .Select(bank => ((ushort)0, (ushort)bank, (ushort)0x8000, Enumerable.Repeat((byte)(bank + 1), 0x4000).ToArray())).ToArray();
        var cartridge = LoadCrt(CreateCrt(3, "JACINT", chips));

        Assert.True(cartridge.WriteRegister(0xFE00, 63));
        Assert.Equal((byte)64, cartridge.Read(2, 0x8000));
    }

    [Fact]
    public void SpeedyCrt_MirrorsEightKiBIntoC1Low()
    {
        var cartridge = LoadCrt(CreateCrt(4, "SPEEDY", (0, 0, 0x8000, Enumerable.Repeat((byte)0xA5, 0x2000).ToArray())));

        Assert.Equal((byte)0xA5, cartridge.Read(2, 0x8000));
        Assert.Equal((byte)0xA5, cartridge.Read(2, 0xA000));
        Assert.False(cartridge.IsMapped(3, 0x8000));
    }

    [Fact]
    public void UnknownCrtMapper_IsRejected()
    {
        var crt = CreateCrt(0xFFFF, "UNKNOWN", (0, 0, 0x8000, new byte[] { 0xEA }));
        var path = WriteCrt(crt);
        try { Assert.Throws<InvalidDataException>(() => Plus4Cartridge.Load(path)); }
        finally { File.Delete(path); }
    }

    [Fact]
    public void RawImages_MapSixteenKiBToC1AndThirtyTwoKiBToC1LowAndHigh()
    {
        var sixteen = new Plus4Cartridge("16k", Enumerable.Repeat((byte)0x16, 0x4000).ToArray());
        var thirtyTwo = new Plus4Cartridge("32k", Enumerable.Repeat((byte)0x32, 0x8000).ToArray());

        Assert.True(sixteen.IsMapped(2, 0x8000));
        Assert.False(sixteen.IsMapped(2, 0xC000));
        Assert.True(thirtyTwo.IsMapped(2, 0x8000));
        Assert.True(thirtyTwo.IsMapped(2, 0xC000));
        Assert.False(thirtyTwo.IsMapped(3, 0x8000));
    }

    [Fact]
    public void MultipleWindowFiles_MapBySuffix()
    {
        var files = new[] { WriteRaw(".c1l", 0x11), WriteRaw(".c2h", 0x22) };
        try
        {
            var cartridge = Plus4Cartridge.Load(files);
            Assert.Equal((byte)0x11, cartridge.Read(2, 0x8000));
            Assert.Equal((byte)0x22, cartridge.Read(3, 0xC000));
            Assert.False(cartridge.IsMapped(2, 0xC000));
        }
        finally { foreach (var file in files) File.Delete(file); }
    }

    [Fact]
    public void FunctionRom_IsRejectedAsCartridgeWithSpecificMessage()
    {
        var path = Path.Combine(Path.GetTempPath(), $"plus4-3plus1-lo-{Guid.NewGuid():N}.bin");
        File.WriteAllBytes(path, new byte[0x4000]);
        try
        {
            var error = Assert.Throws<InvalidDataException>(() => Plus4Cartridge.Load(path));
            Assert.Contains("ROM-em funkcji 3+1", error.Message);
        }
        finally { File.Delete(path); }
    }

    private static Plus4Cartridge LoadCrt(byte[] data)
    {
        var path = WriteCrt(data);
        try { return Plus4Cartridge.Load(path); }
        finally { File.Delete(path); }
    }

    private static string WriteCrt(byte[] data)
    {
        var path = Path.Combine(Path.GetTempPath(), $"plus4-{Guid.NewGuid():N}.crt");
        File.WriteAllBytes(path, data);
        return path;
    }

    private static string WriteRaw(string extension, byte value)
    {
        var path = Path.Combine(Path.GetTempPath(), $"plus4-{Guid.NewGuid():N}{extension}");
        File.WriteAllBytes(path, Enumerable.Repeat(value, 0x4000).ToArray());
        return path;
    }

    private static byte[] CreateCrt(ushort hardwareType, string name, params (ushort Type, ushort Bank, ushort Address, byte[] Data)[] chips)
    {
        var result = new byte[0x40 + chips.Sum(static chip => 0x10 + chip.Data.Length)];
        "PLUS4 CARTRIDGE "u8.CopyTo(result);
        BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(0x10), 0x40);
        BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(0x14), 0x0200);
        BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(0x16), hardwareType);
        Encoding.ASCII.GetBytes(name).AsSpan(0, Math.Min(name.Length, 0x20)).CopyTo(result.AsSpan(0x20));

        var offset = 0x40;
        foreach (var chip in chips)
        {
            "CHIP"u8.CopyTo(result.AsSpan(offset));
            BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(offset + 4), (uint)(0x10 + chip.Data.Length));
            BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(offset + 8), chip.Type);
            BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(offset + 10), chip.Bank);
            BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(offset + 12), chip.Address);
            BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(offset + 14), (ushort)chip.Data.Length);
            chip.Data.CopyTo(result, offset + 0x10);
            offset += 0x10 + chip.Data.Length;
        }
        return result;
    }
}
