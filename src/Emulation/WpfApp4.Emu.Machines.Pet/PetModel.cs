namespace WpfApp4.Emu.Machines.Pet;

/// <summary>Model PET-a: mapa pamięci i warianty sprzętu (klawiatura, CRTC, liczba kolumn).</summary>
/// <param name="Key">Klucz profilu (np. "pet-2001-8k").</param>
/// <param name="DisplayName">Nazwa w liście maszyn.</param>
/// <param name="RamKb">Pamięć konwencjonalna w KiB (8/32/96); pamięć ekranu jest osobno pod 8000h.</param>
/// <param name="BasicAddress">Adres ROM-u BASIC-a (C000h dla BASIC 1/2, B000h dla BASIC 4).</param>
/// <param name="BasicSize">Rozmiar ROM-u BASIC-a (8 KiB dla BASIC 1/2, 12 KiB dla BASIC 4).</param>
/// <param name="Columns">Kolumny ekranu: 40 (2001/4032) albo 80 (8032/8096).</param>
/// <param name="HasCrtc">Kontroler CRTC 6545 pod E880h (modele 4000/8000); 2001 ma układy dyskretne.</param>
/// <param name="ClockHz">Zegar CPU.</param>
/// <param name="RefreshHz">Częstotliwość odświeżania (źródło przerwania 50/60 Hz na CB1 PIA1).</param>
public sealed record PetModel(string Key, string DisplayName, int RamKb, ushort BasicAddress, int BasicSize, int Columns, bool HasCrtc, int ClockHz, int RefreshHz,
    string BoardKey, string RomSetId)
{
    public const int PalClockHz = 1_000_000;
    public const int NtscClockHz = 1_022_727;
    public const ushort VideoRamStart = 0x8000;
    public const int VideoRamSize = 0x0400;   // 40 x 25 znaków
    public const int VideoRamSize80 = 0x0800; // 80 x 25 znaków

    /// <summary>PET 2001-8: 8 KiB RAM, BASIC 1, klawiatura graficzna, bez CRTC.</summary>
    public static PetModel Pet2001Eight { get; } = new(PetModelKeys.Pet2001Eight, "Commodore PET 2001-8", 8, 0xC000, 0x2000, 40, false, PalClockHz, 60, "pet-2001", "basic1");

    public static PetModel Pet2001Sixteen { get; } = new(PetModelKeys.Pet2001Sixteen, "Commodore PET 2001-16", 16, 0xC000, 0x2000, 40, false, PalClockHz, 60, "pet-2001", "basic2");

    /// <summary>PET 2001-32: 32 KiB RAM, BASIC 2, klawiatura graficzna, bez CRTC.</summary>
    public static PetModel Pet2001ThirtyTwo { get; } = new(PetModelKeys.Pet2001ThirtyTwo, "Commodore PET 2001-32", 32, 0xC000, 0x2000, 40, false, PalClockHz, 60, "pet-2001", "basic2");

    public static PetModel Pet4016 { get; } = new(PetModelKeys.Pet4016, "CBM 4016", 16, 0xB000, 0x3000, 40, true, PalClockHz, 50, "pet-4000", "basic4");

    /// <summary>CBM 4032: 32 KiB RAM, BASIC 4, klawiatura graficzna, CRTC 40 kolumn.</summary>
    public static PetModel Pet4032 { get; } = new(PetModelKeys.Pet4032, "CBM 4032", 32, 0xB000, 0x3000, 40, true, PalClockHz, 50, "pet-4000", "basic4");

    /// <summary>CBM 8032: 32 KiB RAM, BASIC 4, klawiatura biznesowa, CRTC 80 kolumn.</summary>
    public static PetModel Pet8032 { get; } = new(PetModelKeys.Pet8032, "CBM 8032", 32, 0xB000, 0x3000, 80, true, PalClockHz, 50, "pet-8000", "basic4");

    /// <summary>CBM 8096: 96 KiB RAM, BASIC 4, CRTC 80 kolumn.</summary>
    public static PetModel Pet8096 { get; } = new(PetModelKeys.Pet8096, "CBM 8096", 96, 0xB000, 0x3000, 80, true, PalClockHz, 50, "pet-8000", "basic4");

    public static IReadOnlyList<PetModel> All { get; } = [Pet2001Eight, Pet2001Sixteen, Pet2001ThirtyTwo, Pet4016, Pet4032, Pet8032, Pet8096];

    public static PetModel? For(string key) => All.FirstOrDefault(model => string.Equals(model.Key, key, StringComparison.OrdinalIgnoreCase));

    public int VideoRamBytes => Columns == 80 ? VideoRamSize80 : VideoRamSize;

    public static int Rows => 25;

    public int RamBytes => RamKb * 1024;

    /// <summary>Czy model ma klawiaturę biznesową (8032/8096); 4032 ma jeszcze klawiaturę graficzną.</summary>
    public bool BusinessKeyboard => Columns == 80;
}
