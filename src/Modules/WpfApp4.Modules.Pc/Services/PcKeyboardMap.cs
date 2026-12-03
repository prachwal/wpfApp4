using System.Windows.Input;

namespace WpfApp4.Modules.Pc.Services;

/// <summary>Klawisze funkcyjne IBM PC/XT jako kody skanowania set 1 (IBM PC Technical Reference, tabela kodów klawiatury).</summary>
public static class PcKeyboardMap
{
    /// <summary>Kod skanowania klawisza (F1 = 3Bh … F10 = 44h) albo 0, gdy klawisz nie ma kodu w tym module.</summary>
    public static byte ScanCode(Key key) => key switch
    {
        >= Key.F1 and <= Key.F10 => (byte)(0x3B + (key - Key.F1)),
        _ => 0,
    };
}
