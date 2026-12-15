using WpfApp4.Emu.Media.Pc;

namespace WpfApp4.Emu.Media.Pc.Tests;

public sealed class IsoImageIdentityTests
{
    [Fact]
    public void Identity_UsesContentsAndPreservesSectorReads()
    {
        string folder = Directory.CreateTempSubdirectory("iso-identity").FullName;
        try
        {
            byte[] data = new byte[4096];
            data[2048] = 0x5A;
            string first = Path.Combine(folder, "first.iso");
            string same = Path.Combine(folder, "same.iso");
            string other = Path.Combine(folder, "other.iso");
            File.WriteAllBytes(first, data);
            File.WriteAllBytes(same, data);
            data[0] = 1;
            File.WriteAllBytes(other, data);
            using var a = IsoImage.Open(first);
            using var b = IsoImage.Open(same);
            using var c = IsoImage.Open(other);
            string identity = a.GetContentIdentity();
            Assert.Equal(identity, b.GetContentIdentity());
            Assert.NotEqual(identity, c.GetContentIdentity());
            byte[] sector = new byte[2048];
            a.ReadSector(1, sector);
            Assert.Equal(0x5A, sector[0]);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }
}
