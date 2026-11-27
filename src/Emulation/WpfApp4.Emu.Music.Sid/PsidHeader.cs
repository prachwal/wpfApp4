using System.Text;
using WpfApp4.Emu.Devices.Sid;
using WpfApp4.Emu.Music.Contracts;

namespace WpfApp4.Emu.Music.Sid;

/// <summary>Zegar maszyny, dla której napisano utwór (bity 2–3 pola flags).</summary>
public enum SidClock { Pal, Ntsc }

/// <summary>
/// Nagłówek pliku PSID/RSID (wersje 1–4) wraz z danymi programu. Format opisuje dokument „SID_file_format.txt” z HVSC:
/// pola wielobajtowe są big-endian, napisy mają 32 bajty (ASCIIZ, Latin-1), a dane zaczynają się pod <see cref="DataOffset"/>.
/// </summary>
public sealed class PsidHeader
{
    private const int V1HeaderLength = 0x76;
    private const int V2HeaderLength = 0x7C;

    private PsidHeader() { }

    /// <summary>true dla „RSID” (wymaga prawdziwego środowiska C64: przerwania ustawia sam program).</summary>
    public bool IsRsid { get; private init; }

    public int Version { get; private init; }

    public int DataOffset { get; private init; }

    /// <summary>Adres ładowania (już po odczycie z pierwszych 2 bajtów danych, gdy pole w nagłówku jest 0).</summary>
    public ushort LoadAddress { get; private init; }

    /// <summary>Adres procedury init (0 w pliku oznacza adres ładowania).</summary>
    public ushort InitAddress { get; private init; }

    /// <summary>Adres procedury play; 0 = program sam instaluje obsługę przerwania.</summary>
    public ushort PlayAddress { get; private init; }

    public int Songs { get; private init; }

    public int StartSong { get; private init; }

    /// <summary>Maska szybkości: bit n = 1 → podutwór n+1 taktowany timerem A CIA1, 0 → przerwaniem pionowym (VBL).</summary>
    public uint Speed { get; private init; }

    public string Title { get; private init; } = "";

    public string Author { get; private init; } = "";

    public string Released { get; private init; } = "";

    public ushort Flags { get; private init; }

    public SidClock Clock { get; private init; }

    /// <summary>Modele kolejnych układów SID (1–3 elementy).</summary>
    public IReadOnlyList<SidModel> Models { get; private init; } = [SidModel.Mos6581];

    /// <summary>Adresy kolejnych układów SID ($D400, opcjonalnie drugi i trzeci).</summary>
    public IReadOnlyList<ushort> SidAddresses { get; private init; } = [0xD400];

    public byte StartPage { get; private init; }

    public byte PageLength { get; private init; }

    /// <summary>Dane programu (bez 2-bajtowego adresu ładowania).</summary>
    public byte[] Data { get; private init; } = [];

    /// <summary>Czy podutwór (od 1) jest taktowany timerem CIA zamiast VBL.</summary>
    public bool UsesCiaTimer(int song) => !IsRsid && ((Speed >> Math.Min(song - 1, 31)) & 1) != 0;

    /// <summary>Sprawdza samą sygnaturę pliku.</summary>
    public static bool HasMagic(ReadOnlySpan<byte> data) =>
        data.Length >= 4 && (data[..4].SequenceEqual("PSID"u8) || data[..4].SequenceEqual("RSID"u8));

    /// <summary>Parsuje nagłówek i dane; rzuca <see cref="MusicFormatException"/> z polskim komunikatem dla plików uszkodzonych lub nieobsługiwanych.</summary>
    public static PsidHeader Parse(ReadOnlySpan<byte> data)
    {
        if (!HasMagic(data)) throw new MusicFormatException("To nie jest plik PSID/RSID (brak sygnatury „PSID” lub „RSID”).");
        if (data.Length < V1HeaderLength) throw new MusicFormatException("Plik SID jest za krótki: nagłówek jest niepełny.");

        var isRsid = data[0] == (byte)'R';
        var version = Word(data, 0x04);
        if (version is < 1 or > 4 || (isRsid && version < 2))
            throw new MusicFormatException($"Nieobsługiwana wersja pliku {(isRsid ? "RSID" : "PSID")}: {version}.");

        var headerLength = version == 1 ? V1HeaderLength : V2HeaderLength;
        if (data.Length < headerLength) throw new MusicFormatException("Plik SID jest za krótki: nagłówek jest niepełny.");
        var dataOffset = Word(data, 0x06);
        if (dataOffset < headerLength || dataOffset > data.Length)
            throw new MusicFormatException($"Nieprawidłowe przesunięcie danych w nagłówku SID: 0x{dataOffset:X}.");

        var flags = version >= 2 ? Word(data, 0x76) : 0;
        if ((flags & 0x02) != 0)
        {
            throw new MusicFormatException(isRsid
                ? "Utwory RSID wymagające interpretera C64 BASIC nie są obsługiwane (brak ROM-ów Commodore)."
                : "Pliki Sidplayer MUS (flaga „PlaySID specific”/Compute! Sidplayer) nie są obsługiwane.");
        }

        var payload = data[dataOffset..];
        var loadAddress = Word(data, 0x08);
        if (loadAddress == 0)
        {
            if (payload.Length < 2) throw new MusicFormatException("Plik SID nie zawiera adresu ładowania w danych.");
            loadAddress = payload[0] | (payload[1] << 8);
            payload = payload[2..];
        }

        if (payload.Length == 0) throw new MusicFormatException("Plik SID nie zawiera danych programu.");
        if (loadAddress + payload.Length > 0x10000)
            throw new MusicFormatException($"Dane programu SID wychodzą poza 64 KiB pamięci (ładowanie od ${loadAddress:X4}, {payload.Length} B).");

        var initAddress = Word(data, 0x0A);
        var playAddress = Word(data, 0x0C);
        if (initAddress == 0) initAddress = loadAddress;
        if (isRsid)
        {
            if (playAddress != 0) throw new MusicFormatException("Nieprawidłowy plik RSID: adres play musi być równy 0.");
            if (loadAddress < 0x07E8) throw new MusicFormatException("Nieprawidłowy plik RSID: adres ładowania poniżej $07E8.");
        }

        var songs = Word(data, 0x0E);
        if (songs is < 1 or > 256) throw new MusicFormatException($"Nieprawidłowa liczba podutworów w pliku SID: {songs}.");
        var startSong = Word(data, 0x10);
        if (startSong < 1 || startSong > songs) startSong = 1;

        var clockBits = (flags >> 2) & 3;
        var models = new List<SidModel> { ModelFrom((flags >> 4) & 3, SidModel.Mos6581) };
        var addresses = new List<ushort> { 0xD400 };
        if (version >= 3) AddExtraSid(data[0x7A], (flags >> 6) & 3, models, addresses);
        if (version >= 4) AddExtraSid(data[0x7B], (flags >> 8) & 3, models, addresses);

        return new PsidHeader
        {
            IsRsid = isRsid,
            Version = version,
            DataOffset = dataOffset,
            LoadAddress = (ushort)loadAddress,
            InitAddress = (ushort)initAddress,
            PlayAddress = (ushort)playAddress,
            Songs = songs,
            StartSong = startSong,
            Speed = (uint)((data[0x12] << 24) | (data[0x13] << 16) | (data[0x14] << 8) | data[0x15]),
            Title = Text(data.Slice(0x16, 32)),
            Author = Text(data.Slice(0x36, 32)),
            Released = Text(data.Slice(0x56, 32)),
            Flags = (ushort)flags,
            Clock = clockBits == 2 ? SidClock.Ntsc : SidClock.Pal,
            Models = models,
            SidAddresses = addresses,
            StartPage = version >= 2 ? data[0x78] : (byte)0,
            PageLength = version >= 2 ? data[0x79] : (byte)0,
            Data = payload.ToArray(),
        };
    }

    // Dodatkowy SID: bajt adresu $xy → $Dxy0; poprawne są parzyste wartości $42–$7F i $E0–$FE (poza obszarem pierwszego układu).
    private static void AddExtraSid(byte addressByte, int modelBits, List<SidModel> models, List<ushort> addresses)
    {
        if (addressByte == 0 || (addressByte & 1) != 0) return;
        if (addressByte is not ((>= 0x42 and <= 0x7F) or (>= 0xE0 and <= 0xFE))) return;
        var address = (ushort)(0xD000 | (addressByte << 4));
        if (addresses.Contains(address)) return;
        addresses.Add(address);
        models.Add(ModelFrom(modelBits, models[0]));
    }

    // 1 = 6581, 2 = 8580, 3 = oba (wybieramy 6581), 0 = nieznany (dla dodatkowych SID-ów: jak pierwszy).
    private static SidModel ModelFrom(int bits, SidModel fallback) => bits switch
    {
        1 or 3 => SidModel.Mos6581,
        2 => SidModel.Mos8580,
        _ => fallback,
    };

    private static int Word(ReadOnlySpan<byte> data, int offset) => (data[offset] << 8) | data[offset + 1];

    private static string Text(ReadOnlySpan<byte> field)
    {
        var end = field.IndexOf((byte)0);
        if (end >= 0) field = field[..end];
        return Encoding.Latin1.GetString(field).Trim();
    }
}
