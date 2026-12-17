using System.Buffers.Binary;
using System.Text;
using Xunit;

namespace WpfApp4.Emu.Machines.Atari800.Tests;

public sealed class AtariCasTapeDeckTests
{
    private static readonly byte[] ExpectedReceivedBytes = [0x55, 0xA3];

    [Fact]
    public void ParseCas_RejectsEmptyTruncatedOrMissingFujiHeader()
    {
        var deck = new AtariCasTapeDeck(() => true, _ => { }, Atari800Bus.NtscClockHz);

        Assert.Throws<InvalidDataException>(() => deck.Load("empty.cas", []));
        Assert.Throws<InvalidDataException>(() => deck.Load("short.cas", "FUJI"u8));
        Assert.Throws<InvalidDataException>(() => deck.Load("badhdr.cas", "DATA\0\0\0\0"u8));

        // FUJI header followed by truncated data payload
        byte[] truncatedData = BuildCas(
            Chunk("FUJI", 0, "Test"u8),
            [.. Encoding.ASCII.GetBytes("data"), 10, 0, 0, 0, 0x01, 0x02]);
        Assert.Throws<InvalidDataException>(() => deck.Load("trunc.cas", truncatedData));

        // Odd-length fsk chunk is invalid
        byte[] oddFsk = BuildCas(
            Chunk("FUJI", 0, []),
            Chunk("fsk ", 0, [0x10, 0x00, 0x20]));
        Assert.Throws<InvalidDataException>(() => deck.Load("oddfsk.cas", oddFsk));
    }

    [Fact]
    public void Load_ParsesFujiBaudDataAndFskChunks_AndTracksState()
    {
        byte[] cas = BuildCas(
            Chunk("FUJI", 0, "Atari Tape"u8),
            Chunk("baud", 1200, []),
            Chunk("data", 10, [0x55]),
            Chunk("fsk ", 5, [0x14, 0x00, 0x0A, 0x00]));

        bool lastLine = true;
        var deck = new AtariCasTapeDeck(() => false, high => lastLine = high, Atari800Bus.NtscClockHz);
        deck.Load("sample.cas", cas);

        Assert.True(deck.HasTape);
        Assert.False(deck.IsPlaying);
        Assert.Equal("sample.cas", deck.TapeName);
        Assert.Equal("Atari Tape", deck.Description);
        Assert.Equal(1200, deck.BaudRate);
        Assert.True(deck.TotalCycles > 0);
        Assert.Equal(0, deck.ElapsedCycles);
        Assert.True(lastLine);

        Assert.True(deck.Play());
        Assert.True(deck.IsPlaying);
        Assert.True(deck.Stop());
        Assert.False(deck.IsPlaying);
        Assert.True(deck.Rewind());
        Assert.Equal(0, deck.ElapsedCycles);
        Assert.True(deck.Eject());
        Assert.False(deck.HasTape);
        Assert.False(deck.Eject());
        Assert.False(deck.Play());
        Assert.False(deck.Stop());
        Assert.False(deck.Rewind());
    }

    [Fact]
    public void Advance_OnlyFeedsBitsWhenPlayingAndMotorActive()
    {
        // 0 ms IRG, single byte 0x00 -> starts immediately with LOW start bit + 8 LOW data bits + HIGH stop bit.
        byte[] cas = BuildCas(
            Chunk("FUJI", 0, []),
            Chunk("baud", 600, []),
            Chunk("data", 0, [0x00]));

        var osRom = new byte[16384];
        var basicRom = new byte[8192];
        var bus = new Atari800Bus(osRom, basicRom, pal: false);
        var deck = new AtariCasTapeDeck(bus);
        deck.Load("motor.cas", cas);

        // Post-reset PIA CRA=0 (CA2 is input/floating high): motor is off.
        Assert.False(bus.SioMotorActive);
        Assert.True(deck.Play());
        deck.Advance(5000);
        Assert.Equal(0, deck.ElapsedCycles);
        Assert.True(bus.SioDataIn);

        // OS sets PACTL ($D302) = $34 -> CA2 output LOW -> motor ON.
        bus.Write(0xD302, 0x34);
        Assert.True(bus.SioMotorActive);

        deck.Advance(100);
        Assert.Equal(100, deck.ElapsedCycles);
        Assert.False(bus.SioDataIn); // Start bit (LOW) driven to SIO Data In

        // OS sets PACTL ($D302) = $3C -> CA2 output HIGH -> motor OFF; line idles high & tape pauses.
        bus.Write(0xD302, 0x3C);
        Assert.False(bus.SioMotorActive);
        deck.Advance(500);
        Assert.Equal(100, deck.ElapsedCycles);
        Assert.True(bus.SioDataIn);

        // Turn motor back on and advance to completion.
        bus.Write(0xD302, 0x34);
        deck.Advance(deck.TotalCycles);
        Assert.False(deck.IsPlaying);
        Assert.Equal(deck.TotalCycles, deck.ElapsedCycles);
        Assert.True(bus.SioDataIn);
    }

    [Fact]
    public void MachineIntegration_PokeyReceivesBytesFromCasDataChunks()
    {
        byte[] cas = BuildCas(
            Chunk("FUJI", 0, "Pokey Test"u8),
            Chunk("baud", 600, []),
            Chunk("data", 20, ExpectedReceivedBytes));

        var osRom = new byte[16384];
        var basicRom = new byte[8192];
        var built = Atari800Machine.CreateXl(osRom, basicRom, pal: false);
        var bus = Assert.IsType<Atari800Bus>(built.Devices["bus"]);
        var cassette = Assert.IsType<AtariCasTapeDeck>(built.Devices["cassette"]);

        cassette.Load("pokey.cas", cas);
        Assert.True(cassette.Play());

        // Configure POKEY for 600 baud async serial receive (NTSC: 1484 + 7 = 1491 cycles/half-bit).
        bus.Write(0xD204, 0xCC); // AUDF3 low
        bus.Write(0xD206, 0x05); // AUDF4 high
        bus.Write(0xD208, 0x28); // AUDCTL: ch3 1.79MHz + ch3+4 joined
        bus.Write(0xD20F, 0x13); // SKCTL: async serial receive enabled
        bus.Write(0xD20E, 0x20); // IRQEN: enable serial input ready IRQ (bit 5)
        bus.Write(0xD302, 0x34); // PACTL: cassette motor ON (CA2 low)

        var received = new List<byte>();
        long totalCycles = cassette.TotalCycles + 5000;
        for (long c = 0; c < totalCycles; c++)
        {
            bus.Advance(1);
            cassette.Advance(1);
            // IRQST ($D20E read) bit 5 == 0 means a serial input byte arrived in SERIN ($D20D).
            if ((bus.Read(0xD20E) & 0x20) == 0)
            {
                received.Add(bus.Read(0xD20D));
                // Acknowledge/re-arm serial input IRQ in IRQEN.
                bus.Write(0xD20E, 0x00);
                bus.Write(0xD20E, 0x20);
            }
        }

        Assert.Equal(ExpectedReceivedBytes, received);
    }

    [Fact]
    public void FskChunk_TogglesSerialInputLineAt100UsResolution()
    {
        // 0 ms IRG, 3 FSK half-pulses of 10 * 100 us = 1 ms each: LOW -> HIGH -> LOW, then idle HIGH.
        byte[] payload = new byte[6];
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(0, 2), 10);
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(2, 2), 10);
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(4, 2), 10);
        byte[] cas = BuildCas(
            Chunk("FUJI", 0, []),
            Chunk("fsk ", 0, payload));

        var transitions = new List<bool>();
        var deck = new AtariCasTapeDeck(() => true, level => transitions.Add(level), 1_000_000);
        deck.Load("fsk.cas", cas);
        Assert.Equal(3000, deck.TotalCycles);

        Assert.True(deck.Play()); // Drives first pulse (false)
        deck.Advance(1000);       // Enters second pulse (true)
        deck.Advance(1000);       // Enters third pulse (false)
        deck.Advance(1000);       // Ends tape, idles high (true)

        Assert.False(deck.IsPlaying);
        Assert.Collection(
            transitions,
            v => Assert.False(v),
            v => Assert.True(v),
            v => Assert.False(v),
            v => Assert.True(v));
    }

    [Fact]
    public void Reset_RewindsWithoutEjectingLoadedTape()
    {
        byte[] cas = BuildCas(
            Chunk("FUJI", 0, []),
            Chunk("data", 5, [0x41]));

        bool line = false;
        var deck = new AtariCasTapeDeck(() => true, high => line = high, Atari800Bus.NtscClockHz);
        deck.Load("keep.cas", cas);
        Assert.True(deck.Play());
        deck.Advance(1000);
        Assert.True(deck.ElapsedCycles > 0);

        deck.Reset();
        Assert.True(deck.HasTape);
        Assert.False(deck.IsPlaying);
        Assert.Equal(0, deck.ElapsedCycles);
        Assert.True(line);
    }

    private static byte[] Chunk(string id, ushort aux, ReadOnlySpan<byte> payload)
    {
        byte[] bytes = new byte[8 + payload.Length];
        Encoding.ASCII.GetBytes(id, bytes.AsSpan(0, 4));
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(4, 2), (ushort)payload.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(6, 2), aux);
        payload.CopyTo(bytes.AsSpan(8));
        return bytes;
    }

    private static byte[] BuildCas(params byte[][] chunks)
    {
        int total = chunks.Sum(c => c.Length);
        byte[] result = new byte[total];
        int offset = 0;
        foreach (byte[] chunk in chunks)
        {
            chunk.CopyTo(result.AsSpan(offset));
            offset += chunk.Length;
        }

        return result;
    }
}
