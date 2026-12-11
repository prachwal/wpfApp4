namespace WpfApp4.Emu.Devices.Cassette;

/// <summary>
/// Plik TZX/CDT → impulsy (każdy = jedno zbocze) w cyklach zegara maszyny.
/// Port z personal-004 (<c>Cpc464CdtImage</c>); poprawka: T-stany TZX są liczone w 3,5 MHz, nie w zegarze maszyny.
/// </summary>
public static class TzxPulses
{
    private const long TzxClockHz = 3_500_000;
    private const int StandardHeaderPilotPulseCount = 8063;
    private const int StandardDataPilotPulseCount = 3223;
    private const int StopPauseMilliseconds = 5_000; // pauza 0 w TZX = zatrzymanie taśmy; 5 s jak w personal-004

    public static int[] Parse(ReadOnlySpan<byte> data, long clockHz)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(clockHz);
        if (data.Length < 10 || !data[..8].SequenceEqual("ZXTape!\x1A"u8))
            throw new InvalidDataException("Plik CDT musi zaczynać się od sygnatury ZXTape! i dwóch bajtów wersji.");

        var pulses = new List<int>();
        var offset = 10;
        while (offset < data.Length)
        {
            var blockOffset = offset;
            var blockId = ReadByte(data, ref offset);
            switch (blockId)
            {
                case 0x10:
                {
                    var pause = ReadUInt16(data, ref offset);
                    var block = ReadBytes(data, ref offset, ReadUInt16(data, ref offset));
                    AddStandardBlock(pulses, block, pause, clockHz);
                    break;
                }
                case 0x11:
                {
                    var pilot = ReadUInt16(data, ref offset);
                    var sync1 = ReadUInt16(data, ref offset);
                    var sync2 = ReadUInt16(data, ref offset);
                    var zero = ReadUInt16(data, ref offset);
                    var one = ReadUInt16(data, ref offset);
                    var pilotCount = ReadUInt16(data, ref offset);
                    var usedBits = ReadByte(data, ref offset);
                    var pause = ReadUInt16(data, ref offset);
                    var block = ReadBytes(data, ref offset, ReadUInt24(data, ref offset));
                    AddRepeated(pulses, pilot, pilotCount, clockHz);
                    AddPulse(pulses, sync1, clockHz);
                    AddPulse(pulses, sync2, clockHz);
                    AddDataBlock(pulses, block, usedBits, zero, one, clockHz);
                    AddPause(pulses, pause, clockHz);
                    break;
                }
                case 0x12:
                    AddRepeated(pulses, ReadUInt16(data, ref offset), ReadUInt16(data, ref offset), clockHz);
                    break;
                case 0x13:
                {
                    var count = ReadByte(data, ref offset);
                    for (var i = 0; i < count; i++)
                        AddPulse(pulses, ReadUInt16(data, ref offset), clockHz);
                    break;
                }
                case 0x14:
                {
                    var zero = ReadUInt16(data, ref offset);
                    var one = ReadUInt16(data, ref offset);
                    var usedBits = ReadByte(data, ref offset);
                    var pause = ReadUInt16(data, ref offset);
                    var block = ReadBytes(data, ref offset, ReadUInt24(data, ref offset));
                    AddDataBlock(pulses, block, usedBits, zero, one, clockHz);
                    AddPause(pulses, pause, clockHz);
                    break;
                }
                case 0x20:
                    AddPause(pulses, ReadUInt16(data, ref offset), clockHz);
                    break;
                case 0x21:
                case 0x30:
                    Skip(data, ref offset, ReadByte(data, ref offset));
                    break;
                case 0x32:
                    Skip(data, ref offset, ReadUInt16(data, ref offset));
                    break;
                case 0x22:
                    break;
                default:
                    throw new InvalidDataException($"Nieobsługiwany blok CDT 0x{blockId:X2} przy offsecie 0x{blockOffset:X}.");
            }
        }

        return pulses.ToArray();
    }

    private static void AddStandardBlock(List<int> pulses, ReadOnlySpan<byte> block, int pauseMilliseconds, long clockHz)
    {
        AddRepeated(pulses, 2168, block.Length > 0 && block[0] == 0 ? StandardHeaderPilotPulseCount : StandardDataPilotPulseCount, clockHz);
        AddPulse(pulses, 667, clockHz);
        AddPulse(pulses, 735, clockHz);
        AddDataBlock(pulses, block, 8, 855, 1710, clockHz);
        AddPause(pulses, pauseMilliseconds, clockHz);
    }

    private static void AddDataBlock(List<int> pulses, ReadOnlySpan<byte> block, int usedBitsInLastByte, int zeroTStates, int oneTStates, long clockHz)
    {
        var lastByteBits = usedBitsInLastByte == 0 ? 8 : usedBitsInLastByte;
        if (lastByteBits is < 1 or > 8)
            throw new InvalidDataException($"Blok CDT nie może używać {usedBitsInLastByte} bitów w ostatnim bajcie.");

        for (var byteIndex = 0; byteIndex < block.Length; byteIndex++)
        {
            var bitCount = byteIndex == block.Length - 1 ? lastByteBits : 8;
            for (var bit = 7; bit >= 8 - bitCount; bit--)
                AddRepeated(pulses, ((block[byteIndex] >> bit) & 1) == 0 ? zeroTStates : oneTStates, 2, clockHz);
        }
    }

    private static void AddPause(List<int> pulses, int milliseconds, long clockHz) =>
        pulses.Add(checked((int)((milliseconds == 0 ? StopPauseMilliseconds : milliseconds) * clockHz / 1000)));

    private static void AddRepeated(List<int> pulses, int tStates, int count, long clockHz)
    {
        var ticks = ToTicks(tStates, clockHz);
        for (var i = 0; i < count; i++)
            pulses.Add(ticks);
    }

    private static void AddPulse(List<int> pulses, int tStates, long clockHz) => pulses.Add(ToTicks(tStates, clockHz));

    private static int ToTicks(int tStates, long clockHz) => (int)Math.Max(1, (long)tStates * clockHz / TzxClockHz);

    private static byte ReadByte(ReadOnlySpan<byte> data, ref int offset)
    {
        EnsureOffset(data, offset, 1);
        return data[offset++];
    }

    private static int ReadUInt16(ReadOnlySpan<byte> data, ref int offset)
    {
        EnsureOffset(data, offset, 2);
        var value = data[offset] | data[offset + 1] << 8;
        offset += 2;
        return value;
    }

    private static int ReadUInt24(ReadOnlySpan<byte> data, ref int offset)
    {
        EnsureOffset(data, offset, 3);
        var value = data[offset] | data[offset + 1] << 8 | data[offset + 2] << 16;
        offset += 3;
        return value;
    }

    private static ReadOnlySpan<byte> ReadBytes(ReadOnlySpan<byte> data, ref int offset, int count)
    {
        EnsureOffset(data, offset, count);
        var value = data.Slice(offset, count);
        offset += count;
        return value;
    }

    private static void Skip(ReadOnlySpan<byte> data, ref int offset, int count)
    {
        EnsureOffset(data, offset, count);
        offset += count;
    }

    private static void EnsureOffset(ReadOnlySpan<byte> data, int offset, int count)
    {
        if (count < 0 || offset < 0 || offset > data.Length - count)
            throw new InvalidDataException($"Blok CDT jest ucięty przy offsecie 0x{offset:X}.");
    }
}
