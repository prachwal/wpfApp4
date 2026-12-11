namespace WpfApp4.Emu.Chips.C64.VicII;

/// <summary>Tryb grafiki VIC-II wybrany bitami ECM, BMM i MCM.</summary>
/// <remarks>
/// Osiem kombinacji bitów daje sześć trybów „oficjalnych" i dwa nieprawidłowe; artykuł
/// wymienia jeszcze trzeci nieprawidłowy, który razem z pierwszym powstaje z tego samego
/// generatora adresów. Idle state nie jest trybem: to stan sekwencera, w którym dane matrix
/// są zerami (patrz <see cref="C64VicIIAddressGenerator"/>).
/// </remarks>
public enum C64VicIIMode
{
    /// <summary>ECM/BMM/MCM = 0/0/0.</summary>
    StandardText,

    /// <summary>ECM/BMM/MCM = 0/0/1.</summary>
    MulticolorText,

    /// <summary>ECM/BMM/MCM = 0/1/0.</summary>
    StandardBitmap,

    /// <summary>ECM/BMM/MCM = 0/1/1.</summary>
    MulticolorBitmap,

    /// <summary>ECM/BMM/MCM = 1/0/0.</summary>
    EcmText,

    /// <summary>ECM/BMM/MCM = 1/0/1: czarny ekran, ale dane grafiki nadal powstają.</summary>
    InvalidText,

    /// <summary>ECM/BMM/MCM = 1/1/0: czarny ekran.</summary>
    InvalidBitmap1,

    /// <summary>ECM/BMM/MCM = 1/1/1: czarny ekran.</summary>
    InvalidBitmap2,
}

/// <summary>Adresy c- i g-accessów oraz interpretacja kodów dla ośmiu trybów grafiki VIC-II.</summary>
/// <remarks>
/// Układy bitów adresów i pól danych są przepisane z artykułu, sekcje 3.7.3.1–3.7.3.9, a nie
/// z implementacji innego emulatora. Tryby nieprawidłowe nie mają osobnej ścieżki: powstają
/// z tego samego generatora, bo różni je wyłącznie maska bitów 9 i 10 adresu oraz zerowe dane
/// matrix, co jest zgodne z opisem artykułu. Idle state nie należy do tego typu: adres
/// g-accessu jest w nim stały (<c>$3FFF</c> albo <c>$39FF</c> przy ECM), a dane matrix są zerami,
/// więc używa się <see cref="C64VicIIPhi1Planner.IdleAddressFor"/> i kodu <c>0</c>.
/// </remarks>
public static class C64VicIIAddressGenerator
{
    /// <summary>Bit ECM w rejestrze <c>$D011</c>.</summary>
    public const byte EcmMask = 0x40;

    /// <summary>Bit BMM w rejestrze <c>$D011</c>.</summary>
    public const byte BmmMask = 0x20;

    /// <summary>Bit MCM w rejestrze <c>$D016</c>.</summary>
    public const byte McmMask = 0x10;

    /// <summary>Liczba adresów jednego wiersza tekstu, czyli długość wiersza matrix.</summary>
    public const int TextLineAddresses = 40;

    /// <summary>Wybiera tryb grafiki z bitów ECM, BMM i MCM.</summary>
    /// <param name="displayControl">Wartość rejestru <c>$D011</c> (ECM w bicie 6, BMM w bicie 5).</param>
    /// <param name="control2">Wartość rejestru <c>$D016</c> (MCM w bicie 4).</param>
    /// <returns>Tryb odpowiadający kombinacji bitów.</returns>
    public static C64VicIIMode SelectMode(byte displayControl, byte control2) =>
        ((displayControl & EcmMask) != 0, (displayControl & BmmMask) != 0, (control2 & McmMask) != 0) switch
        {
            (false, false, false) => C64VicIIMode.StandardText,
            (false, false, true) => C64VicIIMode.MulticolorText,
            (false, true, false) => C64VicIIMode.StandardBitmap,
            (false, true, true) => C64VicIIMode.MulticolorBitmap,
            (true, false, false) => C64VicIIMode.EcmText,
            (true, false, true) => C64VicIIMode.InvalidText,
            (true, true, false) => C64VicIIMode.InvalidBitmap1,
            _ => C64VicIIMode.InvalidBitmap2,
        };

    /// <summary>Czy tryb czyta grafikę z bitmapy, czyli czy adres g-accessu bierze się z VC.</summary>
    public static bool UsesBitmapAddress(C64VicIIMode mode) => mode is
        C64VicIIMode.StandardBitmap or C64VicIIMode.MulticolorBitmap
        or C64VicIIMode.InvalidBitmap1 or C64VicIIMode.InvalidBitmap2;

    /// <summary>Czy tryb jest nieprawidłowy, czyli wyświetla wyłącznie czarne piksele.</summary>
    /// <remarks>
    /// Dane grafiki nadal powstają i mogą wywołać kolizje sprite–grafika, dlatego tryb nie jest
    /// osobnym „trybem pustym", a zwykłym generatorem z zerowanymi bitami 9 i 10 adresu.
    /// </remarks>
    public static bool IsInvalid(C64VicIIMode mode) => mode is
        C64VicIIMode.InvalidText or C64VicIIMode.InvalidBitmap1 or C64VicIIMode.InvalidBitmap2;

    /// <summary>Czy tryb ma o połowę niższą rozdzielczość poziomą, czyli piksele dwubitowe.</summary>
    public static bool IsMulticolorMode(C64VicIIMode mode) => mode is
        C64VicIIMode.MulticolorText or C64VicIIMode.MulticolorBitmap
        or C64VicIIMode.InvalidText or C64VicIIMode.InvalidBitmap2;

    /// <summary>Czy ECM zeruje bity 9 i 10 adresu g-accessu.</summary>
    public static bool ZeroesAddressBitsNineAndTen(C64VicIIMode mode) => mode is
        C64VicIIMode.EcmText or C64VicIIMode.InvalidText
        or C64VicIIMode.InvalidBitmap1 or C64VicIIMode.InvalidBitmap2;

    /// <summary>Adres c-accessu, czyli bity VM rejestru <c>$D018</c> i pełne <c>VC</c>.</summary>
    /// <param name="matrixBase">Baza video matrix z bitów VM rejestru <c>$D018</c>.</param>
    /// <param name="videoCounter">Bieżący 10-bitowy video counter.</param>
    /// <returns>Adres odczytu wiersza matrix; c-access wygląda tak samo w każdym trybie.</returns>
    public static ushort VideoMatrixAddress(ushort matrixBase, ushort videoCounter) =>
        (ushort)(matrixBase | (videoCounter & 0x03FF));

    /// <summary>Kod użyty do adresowania, czyli 6 bitów w trybach z zerowanymi bitami 9 i 10.</summary>
    /// <param name="mode">Tryb grafiki.</param>
    /// <param name="matrixCode">Bajt odczytany w c-accessie, jednoznacznie „character pointer".</param>
    /// <returns>Kod, którego bity trafiają w adres g-accessu.</returns>
    /// <remarks>
    /// W trybie ECM znaki pochodzą z zestawu 64 znaków, bo dwa najstarsze bity kodu wybierają
    /// jedno z czterech teł dla znaku.
    /// </remarks>
    public static byte CharacterCode(C64VicIIMode mode, byte matrixCode) =>
        ZeroesAddressBitsNineAndTen(mode) ? (byte)(matrixCode & 0x3F) : matrixCode;

    /// <summary>Wybór tła w trybie ECM, czyli bity 6 i 7 danych c-accessu.</summary>
    /// <param name="matrixCode">Bajt odczytany w c-accessie.</param>
    /// <returns>0–3, indeks tła <c>$D021</c>–<c>$D024</c>.</returns>
    public static int EcmBackgroundSelection(byte matrixCode) => (matrixCode >> 6) & 0x03;

    /// <summary>Czy pojedynczy znak jest wyświetlany w multicolor, czyli bit 11 danych c-accessu.</summary>
    /// <param name="mode">Tryb grafiki.</param>
    /// <param name="colorNibble">Nibble Color RAM z c-accessu, czyli bity 8–11 danych c-accessu.</param>
    /// <returns>
    /// <see langword="true"/> tylko w trybach tekstowych z MCM, gdzie bit 11 danych wybiera
    /// multicolor dla tego znaku; tryby bitmapowe rozstrzygają to globalnie.
    /// </returns>
    /// <remarks>
    /// Tabela c-data artykułu (3.7.3.2) umieszcza flagę MC na bicie 11, a bity 8–11 to nibble
    /// Color RAM, więc flagą jest bit 3 tego nibla, a nie bit 7 bajtu matrix. Cross-check
    /// z przypiętym VICE (`vicii-draw.c`) potwierdza ten sam warunek dla bajtu koloru.
    /// </remarks>
    public static bool IsMulticolorCharacter(C64VicIIMode mode, byte colorNibble) =>
        (mode is C64VicIIMode.MulticolorText or C64VicIIMode.InvalidText)
        && (colorNibble & 0x08) != 0;

    /// <summary>Adres g-accessu w display state dla wskazanego trybu.</summary>
    /// <param name="mode">Tryb grafiki.</param>
    /// <param name="characterBase">Baza znaków albo bitmapy z bitów CB rejestru <c>$D018</c>.</param>
    /// <param name="videoCounter">Bieżący 10-bitowy video counter, używany w trybach bitmapowych.</param>
    /// <param name="rowCounter">Bieżący 3-bitowy row counter.</param>
    /// <param name="matrixCode">Bajt z wiersza matrix, używany w trybach znakowych.</param>
    /// <returns>14-bitowy adres odczytu grafiki.</returns>
    /// <remarks>
    /// Tryby znakowe składają adres z trzech bitów bazy znaków, kodu znaku i wiersza; tryby
    /// bitmapowe z bitu CB13, dziesięciu bitów <c>VC</c> i wiersza. Gdy ECM jest ustawiony,
    /// bity 9 i 10 adresu są zerowane, więc w trybach bitmapowych <c>VC6</c> i <c>VC7</c> nie
    /// trafiają do adresu, co daje powtórzone sekcje grafiki.
    /// </remarks>
    public static ushort GraphicsAddress(
        C64VicIIMode mode,
        ushort characterBase,
        ushort videoCounter,
        byte rowCounter,
        byte matrixCode)
    {
        ushort addressBase = UsesBitmapAddress(mode)
            ? (ushort)(characterBase & 0x2000)
            : (ushort)(characterBase & 0x3800);
        ushort addressBits = UsesBitmapAddress(mode)
            ? (ushort)((videoCounter & 0x03FF) << 3)
            : (ushort)(CharacterCode(mode, matrixCode) << 3);

        ushort address = (ushort)(addressBase | addressBits | (rowCounter & 0x07));
        return ZeroesAddressBitsNineAndTen(mode) ? (ushort)(address & ~0x0600) : address;
    }
}
