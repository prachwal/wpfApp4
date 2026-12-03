namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>Pomocnicze dla testów AT: każda maszyna ma własny katalog CMOS, żeby testy nie pisały do profilu użytkownika ani sobie nie blokowały plików.</summary>
internal static class AtTestSupport
{
    public static string TempCmosDirectory() => Path.Combine(Path.GetTempPath(), "wpfapp4-at-tests", Guid.NewGuid().ToString("N"));
}
