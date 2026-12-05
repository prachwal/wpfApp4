using System.Windows.Input;

namespace WpfApp4.Modules.Pc.Services;

/// <summary>
/// Klawisze funkcyjne i strzałki IBM PC/XT jako kody skanowania set 1 (IBM 5150/5160 Technical Reference, tabela kodów klawiatury).
/// Klawiatura 83-klawiszowa nie ma osobnych strzałek: strzałki hosta to klawisze bloku numerycznego (7/8/9 ... = 47h-53h), bez prefiksu E0
/// (prefiks E0 pochodzi dopiero z klawiatury 101-klawiszowej AT). Przy wyłączonym NumLock (stan po starcie BIOS-u) BIOS zwraca z nich kody
/// rozszerzone strzałek (00h 48h itd.), przy włączonym cyfry: to zachowanie sprzętu, więc NumLock gościa decyduje, nie klawisz hosta.
/// </summary>
public static class PcKeyboardMap
{
    /// <summary>Kod skanowania klawisza (F1 = 3Bh … F10 = 44h) albo 0, gdy klawisz nie ma kodu w tym module.</summary>
    public static byte ScanCode(Key key) => key switch
    {
        >= Key.F1 and <= Key.F10 => (byte)(0x3B + (key - Key.F1)),
        Key.Up => 0x48,
        Key.Left => 0x4B,
        Key.Right => 0x4D,
        Key.Down => 0x50,
        _ => 0,
    };

    /// <summary>
    /// Left Alt (38h): held together with the key pressed next, so BIOS INT 9 sees Alt+F1 (Volkov Commander drive menu, 6800h).
    /// Left Ctrl and Right Alt are left out on purpose: Windows sends them as a pair for AltGr, which types characters through the text path.
    /// </summary>
    public static byte ModifierScanCode(Key key) => key == Key.LeftAlt ? (byte)0x38 : (byte)0;
}
