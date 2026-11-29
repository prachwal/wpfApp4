namespace WpfApp4.Emu.Machines.Vic20;

internal static class Vic20TapeEncoder
{
    private const int Short = 352;
    private const int Medium = 512;
    private const int Long = 672;
    private const int LeaderCount = 4_000;
    private const int GapCount = 400;

    public static int[] Encode(byte[] header, byte[] payload)
    {
        var pulses = new List<int>();
        AddBlock(pulses, header, LeaderCount, firstCopy: true);
        pulses.AddRange(Enumerable.Repeat(Short, GapCount));
        AddBlock(pulses, header, GapCount, firstCopy: false);
        pulses.AddRange(Enumerable.Repeat(Short, LeaderCount));
        AddBlock(pulses, payload, LeaderCount, firstCopy: true);
        pulses.AddRange(Enumerable.Repeat(Short, GapCount));
        AddBlock(pulses, payload, GapCount, firstCopy: false);
        return [.. pulses];
    }

    private static void AddBlock(List<int> pulses, byte[] data, int leaderCount, bool firstCopy)
    {
        pulses.AddRange(Enumerable.Repeat(Short, leaderCount));
        AddBytes(pulses, Enumerable.Range(1, 9).Reverse().Select(value => (byte)(value | (firstCopy ? 0x80 : 0x00))));
        byte checksum = 0;
        foreach (var value in data)
        {
            AddByte(pulses, value);
            checksum ^= value;
        }
        AddByte(pulses, checksum);
    }

    private static void AddBytes(List<int> pulses, IEnumerable<byte> bytes)
    {
        foreach (var value in bytes) AddByte(pulses, value);
    }

    private static void AddByte(List<int> pulses, byte value)
    {
        pulses.Add(Long);
        pulses.Add(Medium);
        var ones = 0;
        for (var bit = 0; bit < 8; bit++)
        {
            var set = (value & (1 << bit)) != 0;
            if (set) ones++;
            pulses.Add(set ? Medium : Short);
            pulses.Add(set ? Short : Medium);
        }
        var parity = ones % 2 == 0;
        pulses.Add(parity ? Medium : Short);
        pulses.Add(parity ? Short : Medium);
    }
}
