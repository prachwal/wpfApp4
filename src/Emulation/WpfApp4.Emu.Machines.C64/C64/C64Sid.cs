using System.Buffers;
using WpfApp4.Emu.Devices.Sid;

namespace WpfApp4.Emu.Machines.C64;

internal static class C64Sid
{
    public static bool IsSupportedSecondAddress(ushort address) => address is 0xD420 or 0xD500 or 0xDE00;

    public static int ReadMixedSamples(Mos6581Sid first, Mos6581Sid? second, Span<short> destination)
    {
        var firstCount = first.ReadSamples(destination);
        if (second is null) return firstCount;

        var rented = ArrayPool<short>.Shared.Rent(destination.Length);
        try
        {
            var secondary = rented.AsSpan(0, destination.Length);
            var secondCount = second.ReadSamples(secondary);
            for (var index = 0; index < destination.Length; index++)
                destination[index] = (short)(((int)destination[index] + secondary[index]) / 2);
            return Math.Min(firstCount, secondCount);
        }
        finally
        {
            ArrayPool<short>.Shared.Return(rented);
        }
    }
}
