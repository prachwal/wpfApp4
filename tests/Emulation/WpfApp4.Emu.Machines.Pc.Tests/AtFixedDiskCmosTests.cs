using WpfApp4.Emu.Devices.Pc;
using WpfApp4.Emu.Machines.Pc;

namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>Układ CMOS dysku C: AT (12h, 19h, tabela użytkownika 1Bh–23h, suma 2Eh–2Fh) bez ROM-u BIOS-u.</summary>
public sealed class AtFixedDiskCmosTests
{
    private static byte Read(Cmos146818 cmos, byte register)
    {
        cmos.Out(0x70, register);
        return cmos.In(0x71);
    }

    [Fact]
    public void GeometryOutsideTheBiosTable_IsTypeFortySevenWithTheUserTableInCmos()
    {
        var cmos = new Cmos146818();

        // 1024/4/17 (obraz 32 MB spoza tabeli): cylindry 0x0400, głowice 4, sektory 17.
        AtFixedDiskTypes.WriteCmos(cmos, 1024, 4, 17);

        Assert.Equal(0xF0, Read(cmos, 0x12));
        Assert.Equal(47, Read(cmos, 0x19));
        Assert.Equal(0x00, Read(cmos, 0x1B));
        Assert.Equal(0x04, Read(cmos, 0x1C));
        Assert.Equal(4, Read(cmos, 0x1D));
        Assert.Equal(0x00, Read(cmos, 0x1E)); // write precomp = cylindry
        Assert.Equal(0x04, Read(cmos, 0x1F));
        Assert.Equal(0x00, Read(cmos, 0x20)); // 4 głowice: bit 3 wyłączony
        Assert.Equal(0x00, Read(cmos, 0x21)); // landing zone = cylindry
        Assert.Equal(0x04, Read(cmos, 0x22));
        Assert.Equal(17, Read(cmos, 0x23));
    }

    [Fact]
    public void UserTable_SetsTheMoreThanEightHeadsBitAndTheDiskDNibbleSurvives()
    {
        var cmos = new Cmos146818();
        cmos.SetFixedDiskType(0x02); // dysk D: w młodszym nibble przed zapisem typu 47

        AtFixedDiskTypes.WriteCmos(cmos, 612, 9, 17);

        Assert.Equal(0xF2, Read(cmos, 0x12));
        Assert.Equal(0x08, Read(cmos, 0x20));
        Assert.Equal(612 & 0xFF, Read(cmos, 0x1B));
        Assert.Equal(612 >> 8, Read(cmos, 0x1C));
        Assert.Equal(9, Read(cmos, 0x1D));
    }

    [Fact]
    public void ChecksumAtTwoEhTwoFh_IsTheSumOfTenToTwoDh()
    {
        var cmos = new Cmos146818();

        AtFixedDiskTypes.WriteCmos(cmos, 612, 4, 17);

        var sum = 0;
        for (byte register = 0x10; register <= 0x2D; register++) sum += Read(cmos, register);
        Assert.Equal(sum >> 8, Read(cmos, 0x2E));
        Assert.Equal(sum & 0xFF, Read(cmos, 0x2F));
    }

    [Theory]
    [InlineData(306, 4, 17, 0x10)] // typ 1 z tabeli BIOS-u
    [InlineData(733, 7, 17, 0xE0)] // typ 14
    public void GeometryInTheBiosTable_UsesThatTypeAndNoUserTable(int cylinders, int heads, int sectors, int expected12h)
    {
        var cmos = new Cmos146818();

        AtFixedDiskTypes.WriteCmos(cmos, cylinders, heads, sectors);

        Assert.Equal(expected12h, Read(cmos, 0x12));
        Assert.Equal(0, Read(cmos, 0x19));
    }
}
