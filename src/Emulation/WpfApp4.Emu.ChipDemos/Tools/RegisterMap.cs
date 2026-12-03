namespace WpfApp4.Emu.ChipDemos.Tools;

public enum RegisterAccess { ReadWrite, ReadOnly, WriteOnly, Strobe }
public sealed record RegisterInfo(string Name, int Offset, RegisterAccess Access, byte Mask = 0xFF, bool PatternSafe = false, Func<byte, string>? Decode = null);

public static class RegisterTester
{
    private static readonly byte[] Patterns = [0x00, 0xFF, 0x55, 0xAA];
    public static IEnumerable<DemoCheck> Run(Func<ChipBus> createFresh, IReadOnlyList<RegisterInfo> map)
    {
        ArgumentNullException.ThrowIfNull(createFresh); ArgumentNullException.ThrowIfNull(map);
        foreach (var register in map)
        {
            if (register.PatternSafe && register.Access == RegisterAccess.ReadWrite)
            {
                foreach (var pattern in Patterns)
                {
                    DemoCheck check;
                    try
                    {
                        var bus = createFresh();
                        bus.Write(register.Offset, pattern);
                        var actual = (byte)(bus.Read(register.Offset) & register.Mask);
                        var expected = (byte)(pattern & register.Mask);
                        check = DemoCheck.Equal($"{register.Name} wzorzec {pattern:X2}", expected, actual);
                    }
                    catch (Exception ex) { check = DemoCheck.True($"{register.Name} wzorzec {pattern:X2}", false, "zapis i odczyt bez wyjątku", ex.GetBaseException().Message); }
                    yield return check;
                }
            }
            else
            {
                DemoCheck check;
                try { _ = createFresh().Read(register.Offset); check = DemoCheck.True($"{register.Name} odczyt", true, "odczyt dostępny", "odczyt bez wyjątku"); }
                catch (Exception ex) { check = DemoCheck.True($"{register.Name} odczyt", false, "odczyt dostępny", ex.GetBaseException().Message); }
                yield return check;
            }
        }
    }
}
