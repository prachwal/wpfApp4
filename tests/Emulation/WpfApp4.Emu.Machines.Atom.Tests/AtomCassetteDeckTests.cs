using Xunit;
using WpfApp4.Emu.Abstractions.Keyboard;

namespace WpfApp4.Emu.Machines.Atom.Tests;

public sealed class AtomCassetteDeckTests
{
    [Fact]
    public void ShiftedKeyDrivesTheAtomShiftInputUntilReleased()
    {
        AtomBus bus = new();
        Assert.True(bus.SetPcKey(PcKey.D8, PcKeyModifiers.Shift, true));
        bus.Write(0xB003, 0x8B);
        bus.Write(0xB000, 3);
        Assert.Equal(0, bus.Read(0xB001) & 0x84);
        bus.SetPcKey(PcKey.D8, PcKeyModifiers.None, false);
        Assert.Equal(0x84, bus.Read(0xB001) & 0x84);
    }

    private static readonly byte[] SingleBlock = [0x2A, 0x2A, 0x2A, 0x2A, 0x41, 0x42, 0x43, 0x0D,
        0x40, 0, 0, 1, 0x12, 0x34, 0x29, 0, 1, 2, 0x2E];

    private static byte[] Tap(int size)
    {
        byte[] image = new byte[22 + size];
        "ABC"u8.CopyTo(image);
        image[17] = 0x29;
        image[18] = 0x34;
        image[19] = 0x12;
        image[20] = (byte)size;
        image[21] = (byte)(size >> 8);
        return image;
    }

    [Fact]
    public void TapProducesNamedCosBlockWithChecksum()
    {
        byte[] image = Tap(2);
        image[22] = 1;
        image[23] = 2;
        Assert.Equal(SingleBlock, Assert.Single(AtomTapConverter.EncodeBlocks(image)));
    }

    [Fact]
    public void TapSplitsAtPageBoundaryAndAdvancesLoadAddress()
    {
        byte[][] blocks = AtomTapConverter.EncodeBlocks(Tap(257));
        Assert.Equal(2, blocks.Length);
        Assert.Equal(0xC0, blocks[0][8]);
        Assert.Equal(0xFF, blocks[0][11]);
        Assert.Equal(0x60, blocks[1][8]);
        Assert.Equal(1, blocks[1][10]);
        Assert.Equal(0x2A, blocks[1][14]);
        Assert.Equal(0, blocks[1][15]);
    }

    [Fact]
    public void TapMarksMiddleAndLastBlocks()
    {
        byte[][] blocks = AtomTapConverter.EncodeBlocks(Tap(513));
        Assert.Equal(0xC0, blocks[0][8]);
        Assert.Equal(0xE0, blocks[1][8]);
        Assert.Equal(0x60, blocks[2][8]);
        Assert.Equal(2, blocks[2][10]);
    }

    [Fact]
    public void TapHasHalfSecondHighToneBetweenHeaderAndData()
    {
        AtomCassetteDeck deck = new();
        deck.Load(Tap(1), false);
        deck.Play();
        // Four seconds of carrier followed by the 16-byte ABC header.
        deck.Advance(4_000_000 + 16 * 10 * 3333);
        int start = deck.Capture().Index;
        deck.Advance(500_000);
        Assert.Equal(2400, deck.Capture().Index - start);
    }

    [Fact]
    public void TapRejectsTruncatedAndRawData()
    {
        Assert.Throws<InvalidDataException>(() => AtomTapConverter.EncodeBlocks([0x55]));
        byte[] image = Tap(2);
        Array.Resize(ref image, image.Length - 1);
        Assert.Throws<InvalidDataException>(() => new AtomCassetteDeck().Load(image, false));
    }

    [Fact]
    public void UefAcceptsAtomBaudAndRestoresPlayback()
    {
        byte[] image = [.. "UEF File!\0"u8, 0, 0,
            0x17, 0x01, 2, 0, 0, 0, 0x2C, 0x01,
            0x00, 0x01, 1, 0, 0, 0, 0x55];
        AtomCassetteDeck deck = new();
        deck.Load(image, false, true);
        deck.Play();
        deck.Advance(1000);
        AtomCassetteDeck restored = new();
        restored.Restore(deck.Capture());
        deck.Advance(2000);
        restored.Advance(2000);
        Assert.Equal(deck.Capture().Index, restored.Capture().Index);
        Assert.Equal(deck.Level, restored.Level);
    }

    [Fact]
    public void UefRejectsTruncatedChunk()
    {
        byte[] image = [.. "UEF File!\0"u8, 0, 0, 0x00, 0x01, 4, 0, 0, 0, 0x55];
        Assert.Throws<InvalidDataException>(() => new AtomCassetteDeck().Load(image, false, true));
    }

    [Fact]
    public void TapPlaybackAndStateResumeAtSamePosition()
    {
        AtomCassetteDeck deck = new();
        deck.Load(Tap(1), false);
        deck.Play();
        deck.Advance(12345);
        AtomCassetteState state = deck.Capture();
        AtomCassetteDeck restored = new();
        restored.Restore(state);
        deck.Advance(54321);
        restored.Advance(54321);
        Assert.Equal(deck.Capture().Index, restored.Capture().Index);
        Assert.Equal(deck.Capture().Remaining, restored.Capture().Remaining);
        Assert.Equal(deck.Level, restored.Level);
    }

    [Fact]
    public void BusExposesCassetteOnPortC()
    {
        AtomBus bus = new();
        bus.Cassette.Load(Tap(1), false);
        bus.Cassette.Play();
        bus.Advance(250);
        bus.Write(0xB003, 0x9B);
        Assert.NotEqual(0, bus.Read(0xB002) & 0x20);
    }
}
