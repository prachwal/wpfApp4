using System.Buffers.Binary;
using System.Security.Cryptography;
using WpfApp4.Emu.Music.AdLib;

namespace WpfApp4.Emu.Music.AdLib.Tests;

public sealed class Ym3812ReferenceTests
{
    private static void Write(AdLibOpl2 chip, byte register, byte value)
    {
        chip.Out(0x388, register);
        chip.Out(0x389, value);
    }

    // Native-rate hashes from the pinned ymfm reference in tools/diagnostics/opl2.
    [Theory]
    [InlineData(0, "ec32bddf884c6d604b7228394035c8d542ec82f9b516d7e016a67bd94826dbe5")]
    [InlineData(1, "7f033b47c5e90473ae16dc7fad9b18356babecc8d9c8650437b10e59c7722824")]
    [InlineData(2, "6116a3d375e874222315cbf25ac89ed54362201681e44f591e14887a25c4a313")]
    [InlineData(3, "d9de6a588602ea2aaf509758e468dd274044a23ea00fca0ae51cff000de68450")]
    public void WaveformAndRelease_MatchYmfm(int waveform, string expected)
    {
        var chip = new AdLibOpl2(3_579_545);
        Write(chip, 1, 0x20);
        Write(chip, 0x20, 0x21); Write(chip, 0x23, 0x21);
        Write(chip, 0x40, 0x10); Write(chip, 0x43, 0);
        Write(chip, 0x60, 0xF2); Write(chip, 0x63, 0xF2);
        Write(chip, 0x80, 0x45); Write(chip, 0x83, 0x45);
        Write(chip, 0xE0, (byte)waveform); Write(chip, 0xE3, (byte)waveform);
        Write(chip, 0xC0, 6); Write(chip, 0xA0, 0x44); Write(chip, 0xB0, 0x32);
        var bytes = new byte[5120 * sizeof(int)];
        for (var i = 0; i < 5120; i++)
        {
            if (i == 4096) Write(chip, 0xB0, 0x12);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(i * sizeof(int)), (int)chip.GenerateChipSample());
        }
        Assert.Equal(expected, Convert.ToHexStringLower(SHA256.HashData(bytes)));
    }

    [Fact]
    public void Timers_MaskReloadAndResetMatchReference()
    {
        var chip = new AdLibOpl2(3_579_545);
        Write(chip, 2, 255); Write(chip, 3, 255); Write(chip, 4, 3);
        chip.Advance(287);
        Assert.Equal(0x06, chip.Status);
        chip.Advance(1);
        Assert.Equal(0xC6, chip.Status);
        Write(chip, 4, 0x80);
        Assert.Equal(0x06, chip.Status);
        chip.Advance(864);
        Assert.Equal(0xE6, chip.Status);
        Write(chip, 4, 0x63);
        chip.Advance(1152);
        Assert.Equal(0x06, chip.Status);
        Write(chip, 4, 3);
        Assert.Equal(0xE6, chip.Status);
    }

    [Fact]
    public void Snapshot_RestoresPendingKeysEnvelopeAndTimer()
    {
        var chip = new AdLibOpl2(4_772_727);
        Write(chip, 0x20, 0xE1); Write(chip, 0x23, 0xE1);
        Write(chip, 0x60, 0xF4); Write(chip, 0x63, 0xF4);
        Write(chip, 0xA0, 0x80); Write(chip, 0xB0, 0x32);
        Write(chip, 2, 255); Write(chip, 4, 1);
        chip.Advance(12345);
        Write(chip, 0xB0, 0x12);
        var state = chip.CaptureState();
        var copy = new AdLibOpl2(4_772_727);
        copy.RestoreState(state);
        for (var i = 0; i < 1024; i++) Assert.Equal(chip.GenerateChipSample(), copy.GenerateChipSample());
        chip.Advance(1234); copy.Advance(1234);
        Assert.Equal(chip.Status, copy.Status);
    }
}
