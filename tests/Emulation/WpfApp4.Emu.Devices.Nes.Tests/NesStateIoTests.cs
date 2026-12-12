using WpfApp4.Emu.Devices.Nes;

namespace WpfApp4.Emu.Devices.Nes.Tests;

public sealed class NesStateIoTests
{
    private static void Sync(NesStateIo io, ref bool flag, ref byte b, ref ushort us, ref int i, ref long l, ref ulong ul, ref float f, byte[] bytes, uint[] words, long[] longs)
    {
        io.Sync(ref flag);
        io.Sync(ref b);
        io.Sync(ref us);
        io.Sync(ref i);
        io.Sync(ref l);
        io.Sync(ref ul);
        io.Sync(ref f);
        io.Sync(bytes);
        io.Sync(words);
        io.Sync(longs);
    }

    [Fact]
    public void Every_Type_Round_Trips_Through_One_Method()
    {
        bool flag = true;
        byte b = 0xA5;
        ushort us = 0xBEEF;
        int i = -123_456;
        long l = long.MinValue + 7;
        ulong ul = ulong.MaxValue - 3;
        float f = 0.3125f;
        byte[] bytes = [1, 2, 3];
        uint[] words = [0xFF000001, 0x12345678];
        long[] longs = [-1, long.MaxValue];

        var writer = NesStateIo.CreateWriter();
        Sync(writer, ref flag, ref b, ref us, ref i, ref l, ref ul, ref f, bytes, words, longs);
        byte[] data = writer.ToArray();

        bool flag2 = false;
        byte b2 = 0;
        ushort us2 = 0;
        int i2 = 0;
        long l2 = 0;
        ulong ul2 = 0;
        float f2 = 0;
        byte[] bytes2 = new byte[3];
        uint[] words2 = new uint[2];
        long[] longs2 = new long[2];
        var reader = NesStateIo.CreateReader(data);
        Sync(reader, ref flag2, ref b2, ref us2, ref i2, ref l2, ref ul2, ref f2, bytes2, words2, longs2);

        Assert.True(reader.IsReading);
        Assert.True(flag2);
        Assert.Equal(b, b2);
        Assert.Equal(us, us2);
        Assert.Equal(i, i2);
        Assert.Equal(l, l2);
        Assert.Equal(ul, ul2);
        Assert.Equal(f, f2);
        Assert.Equal(bytes, bytes2);
        Assert.Equal(words, words2);
        Assert.Equal(longs, longs2);
        reader.EnsureEnd();
    }

    [Fact]
    public void Truncated_Or_Oversized_Data_Is_Rejected()
    {
        var writer = NesStateIo.CreateWriter();
        int value = 5;
        writer.Sync(ref value);
        byte[] data = writer.ToArray();

        int target = 0;
        long wide = 0;
        Assert.Throws<InvalidDataException>(() =>
        {
            var reader = NesStateIo.CreateReader(data);
            reader.Sync(ref target);
            reader.Sync(ref wide); // nothing left
        });

        var extra = NesStateIo.CreateReader([.. data, 9]);
        extra.Sync(ref target);
        Assert.Throws<InvalidDataException>(extra.EnsureEnd);
    }

    [Fact]
    public void Resampler_State_Restores_Filters_Accumulators_And_Ring()
    {
        static void Feed(NesAudioResampler resampler, int count, int seed)
        {
            var random = new Random(seed);
            for (int i = 0; i < count; i++)
            {
                resampler.Push((float)random.NextDouble());
            }
        }

        var source = new NesAudioResampler(1_789_773);
        Feed(source, 20_000, 1); // leaves a partial output sample, filter state and unread ring samples

        var writer = NesStateIo.CreateWriter();
        source.SyncState(writer);

        var copy = new NesAudioResampler(1_789_773);
        Feed(copy, 777, 99); // different history
        var reader = NesStateIo.CreateReader(writer.ToArray());
        copy.SyncState(reader);
        reader.EnsureEnd();

        Feed(source, 50_000, 2);
        Feed(copy, 50_000, 2);
        var a = new short[2000];
        var b = new short[2000];
        int countA = source.ReadSamples(a);
        int countB = copy.ReadSamples(b);

        Assert.Equal(countA, countB);
        Assert.True(countA > 1000);
        Assert.Equal(a, b);
    }
}
