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
        Key.A => 0x1E,
        Key.B => 0x30,
        Key.C => 0x2E,
        Key.D => 0x20,
        Key.E => 0x12,
        Key.F => 0x21,
        Key.G => 0x22,
        Key.H => 0x23,
        Key.I => 0x17,
        Key.J => 0x24,
        Key.K => 0x25,
        Key.L => 0x26,
        Key.M => 0x32,
        Key.N => 0x31,
        Key.O => 0x18,
        Key.P => 0x19,
        Key.Q => 0x10,
        Key.R => 0x13,
        Key.S => 0x1F,
        Key.T => 0x14,
        Key.U => 0x16,
        Key.V => 0x2F,
        Key.W => 0x11,
        Key.X => 0x2D,
        Key.Y => 0x15,
        Key.Z => 0x2C,
        Key.Up => 0x48,
        Key.Left => 0x4B,
        Key.Right => 0x4D,
        Key.Down => 0x50,
        _ => 0,
    };

    /// <summary>
    /// Left Ctrl (1Dh) and Left Alt (38h) are set 1 modifiers. Right Alt is left out because Windows sends it with Left Ctrl for AltGr text input.
    /// </summary>
    public static byte ModifierScanCode(Key key) => key switch
    {
        Key.LeftCtrl => 0x1D,
        Key.LeftAlt => 0x38,
        _ => 0,
    };
}
