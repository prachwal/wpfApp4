using System.Text;
using WpfApp4.Emu.Abstractions.Media;
using WpfApp4.Emu.Media.Apple2;
using Xunit;

namespace WpfApp4.Emu.Media.Apple2.Tests;

public sealed class ProDosMediaFormatTests
{
    [Fact]
    public void CreateWriteReadAndDelete_WorkOnProDosVolume()
    {
        var fmt = new ProDosMediaFormat();
        byte[] raw = fmt.CreateImage("APPLE2E", blocks: 64);
        Assert.Equal(64 * ProDosMediaFormat.BlockSize, raw.Length);
        Assert.Equal(95, fmt.Probe("test.hdv", raw));

        var img = Assert.IsAssignableFrom<IWritableMediaImage>(fmt.Open("test.hdv", raw));
        Assert.Equal("APPLE2E", img.Title);
        Assert.Empty(img.Entries);

        byte[] text = Encoding.ASCII.GetBytes("HELLO PRODOS\rLOREM IPSUM");
        Assert.True(img.WriteFile("HELLO.TXT", text, "TXT"));
        Assert.Single(img.Entries);
        Assert.Equal("HELLO.TXT", img.Entries[0].Name);
        Assert.Equal("TXT", img.Entries[0].Type);
        Assert.Equal(text.Length, img.Entries[0].Size);

        MediaPreview preview = img.Preview(img.Entries[0]);
        Assert.Equal("HELLO PRODOS\nLOREM IPSUM", preview.Text);

        // Sapling file (> 512 bytes)
        byte[] big = new byte[1200];
        Array.Fill(big, (byte)'X');
        Assert.True(img.WriteFile("BIG.BIN", big, "BIN"));
        Assert.Equal(2, img.Entries.Count);
        Assert.Equal(big, img.ReadEntry(img.Entries[1]).ToArray());

        // Delete
        Assert.True(img.DeleteFile("HELLO.TXT"));
        Assert.Single(img.Entries);
        Assert.Equal("BIG.BIN", img.Entries[0].Name);
    }
}
