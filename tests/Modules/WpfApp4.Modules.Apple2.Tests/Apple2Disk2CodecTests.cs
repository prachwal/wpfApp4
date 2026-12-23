using System.IO;
using WpfApp4.Emu.Machines.Apple2;
using WpfApp4.Modules.Apple2.Services;

namespace WpfApp4.Modules.Apple2.Tests;

public sealed class Apple2Disk2CodecTests
{
    [Fact]
    public void FiveAndThreeTracksRoundTripThirteenSectorDosOrdering()
    {
        byte[] image = new byte[Apple2Disk2Codec13.ImageSize];
        new Random(0xD132).NextBytes(image);

        byte[][] tracks = Apple2Disk2Codec13.Encode(image);
        byte[] firstTrackDecoded = new byte[image.Length];
        Assert.Equal(Apple2Disk2Codec13.SectorCount,
            Apple2Disk2Codec13.DecodeTrack(tracks[0], 0, firstTrackDecoded));
        byte[] decoded = Apple2Disk2Codec13.Decode(tracks, new byte[image.Length]);

        Assert.All(tracks, track => Assert.Equal(Apple2Disk2Codec13.TrackByteCount, track.Length));
        Assert.Equal(image, decoded);
    }

    [Fact]
    public void FiveAndThreeCodecRejectsImagesOutsideTheD13Geometry()
    {
        Assert.Throws<InvalidDataException>(() => Apple2Disk2Codec13.Encode(new byte[Apple2Disk2Codec13.ImageSize - 1]));
        Assert.Throws<ArgumentException>(() => Apple2Disk2Codec13.Decode([], new byte[Apple2Disk2Codec13.ImageSize]));
    }

    [Fact]
    public void ThirteenSectorMediaWritesChangedSectorBackToD13()
    {
        string directory = Directory.CreateTempSubdirectory("apple2-d13-").FullName;
        try
        {
            string path = Path.Combine(directory, "disk.d13");
            byte[] original = new byte[Apple2Disk2Codec13.ImageSize];
            new Random(0xD132).NextBytes(original);
            File.WriteAllBytes(path, original);
            byte[] expected = original.ToArray();
            expected[4 * Apple2Disk2Card.SectorSize + 17] ^= 0x5A;

            Apple2Disk2Card card = new(new byte[Apple2Disk2Card.PromSize], new byte[Apple2Disk2Card.PromSize], 13);
            Apple2Disk2Media media = Apple2Disk2Media.Open(path);
            media.InsertInto(card, 0);
            // Replace the encoded track with the changed sector, then write its first sync byte.
            byte[] track = Apple2Disk2Codec13.Encode(expected)[0];
            card.SetTrack(0, 0, track);
            card.ReadIo(9);
            card.ReadIo(15);
            card.WriteIo(13, 0xFF);
            card.ReadIo(12);

            Assert.True(media.SaveFrom(card, 0));
            Assert.Equal(expected, File.ReadAllBytes(path));
            Assert.Equal(original, File.ReadAllBytes(path + ".bak"));
            Assert.False(card.HasUnsavedChanges(0));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SixAndTwoTracksRoundTripDosAndProDosSectorOrders(bool prodosOrder)
    {
        byte[] image = new byte[Apple2Disk2Card.ImageSize];
        new Random(0xD152).NextBytes(image);
        Span<byte> encodedSector = stackalloc byte[343];
        Span<byte> decodedSector = stackalloc byte[Apple2Disk2Card.SectorSize];
        Apple2Disk2Codec.EncodeSixAndTwo(encodedSector, image.AsSpan(0, Apple2Disk2Card.SectorSize));
        Assert.True(Apple2Disk2Codec.TryDecodeSixAndTwo(encodedSector, decodedSector));
        Assert.Equal(image.AsSpan(0, Apple2Disk2Card.SectorSize).ToArray(), decodedSector.ToArray());

        byte[][] tracks = Apple2Disk2Codec.Encode(image, prodosOrder);
        byte[] firstTrackDecoded = new byte[image.Length];
        Assert.Equal(Apple2Disk2Card.SectorCount,
            Apple2Disk2Codec.DecodeTrack(tracks[0], 0, prodosOrder ? 8 : 7, firstTrackDecoded));
        byte[] decoded = Apple2Disk2Codec.Decode(tracks, prodosOrder, new byte[image.Length]);

        Assert.All(tracks, track => Assert.Equal(Apple2Disk2Codec.TrackByteCount, track.Length));
        Assert.Equal(image, decoded);
    }

    [Fact]
    public void Disk2MediaAcceptsDskExtensionAsDosOrder()
    {
        string path = Path.Combine(Path.GetTempPath(), $"apple2-dsk-{Guid.NewGuid():N}.dsk");
        try
        {
            byte[] image = new byte[Apple2Disk2Card.ImageSize];
            image[0] = 0xA5;
            File.WriteAllBytes(path, image);

            Apple2Disk2Media media = Apple2Disk2Media.Open(path, writable: false);
            Assert.Equal(Apple2Disk2Card.SectorCount, media.SectorsPerTrack);
            Assert.False(media.Writable);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void SessionSelectsApple2PlusProfile()
    {
        using Apple2EmulatorSession session = new();
        Assert.Equal("apple2-48k", session.SelectedProfileId);
        Assert.Contains(session.Profiles, p => p.Id == "apple2-plus");
        Assert.True(session.SelectProfile("apple2-plus"));
        Assert.Equal("apple2-plus", session.SelectedProfileId);
        Assert.True(session.HasLanguageCard);
        Assert.Equal("fx80", session.PrinterStatus?.ProfileId);
        Assert.True(session.SelectProfile("apple2-plus-gaming"));
        Assert.True(session.HasLanguageCard);
        Assert.Null(session.PrinterStatus);
        Assert.True(session.SelectProfile("apple2-plus-office"));
        Assert.True(session.HasSuperSerialCard);
        Assert.Equal("fx80", session.PrinterStatus?.ProfileId);
        Assert.True(session.SelectProfile("apple2-plus-prodos"));
        Assert.Equal("apple2-plus-prodos", session.SelectedProfileId);
        Assert.True(session.HasMemoryExpansionCard);
        Assert.True(session.HasClockCard);
        Assert.True(session.SelectProfile("apple2-plus-cpm"));
        Assert.Equal("apple2-plus-cpm", session.SelectedProfileId);
        Assert.True(session.HasEightyColumnCard);
        Assert.True(session.HasZ80Card);
        Assert.False(session.SelectProfile("non-existent-profile"));
    }
}
