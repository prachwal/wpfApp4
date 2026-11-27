using System.Buffers.Binary;
using System.Text;

namespace WpfApp4.Emu.Abstractions.Snapshots;

/// <summary>Wersjonowany kontener pliku stanu maszyny.</summary>
public static class MachineSnapshotFile
{
    public const ushort CurrentVersion = 1;
    private const int MaxSections = 256;
    private const int MaxFileSize = 128 * 1024 * 1024;
    private static ReadOnlySpan<byte> Signature => "WPFMSNP\0"u8;

    public static byte[] Serialize(MachineSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (string.IsNullOrWhiteSpace(snapshot.MachineKey)) throw new ArgumentException("Klucz maszyny nie moze byc pusty.", nameof(snapshot));
        if (snapshot.FormatVersion != CurrentVersion) throw new ArgumentOutOfRangeException(nameof(snapshot), "Nieobslugiwana wersja migawki.");
        if (snapshot.Sections.Count > MaxSections) throw new ArgumentException("Migawka zawiera zbyt wiele sekcji.", nameof(snapshot));

        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(Signature);
            writer.Write(snapshot.FormatVersion);
            writer.Write(snapshot.MachineKey);
            writer.Write(snapshot.Sections.Count);
            foreach (var section in snapshot.Sections.OrderBy(static item => item.Key, StringComparer.Ordinal))
            {
                if (string.IsNullOrWhiteSpace(section.Key) || section.Value is null) throw new ArgumentException("Nieprawidlowa sekcja migawki.", nameof(snapshot));
                writer.Write(section.Key);
                writer.Write(section.Value.Length);
                writer.Write(section.Value);
            }
        }
        if (stream.Length + sizeof(uint) > MaxFileSize) throw new ArgumentException("Plik migawki jest zbyt duzy.", nameof(snapshot));
        var payload = stream.ToArray();
        var result = new byte[payload.Length + sizeof(uint)];
        payload.CopyTo(result, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(payload.Length), ComputeCrc32(payload));
        return result;
    }

    public static MachineSnapshot Parse(ReadOnlySpan<byte> file, string? expectedMachineKey = null)
    {
        if (file.Length < Signature.Length + sizeof(ushort) + sizeof(uint) || file.Length > MaxFileSize)
            throw new InvalidDataException("Nieprawidlowa dlugosc pliku migawki.");
        var payload = file[..^sizeof(uint)];
        var expectedCrc = BinaryPrimitives.ReadUInt32LittleEndian(file[^sizeof(uint)..]);
        if (ComputeCrc32(payload) != expectedCrc) throw new InvalidDataException("Suma kontrolna pliku migawki jest nieprawidlowa.");

        using var stream = new MemoryStream(payload.ToArray(), writable: false);
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        if (!reader.ReadBytes(Signature.Length).AsSpan().SequenceEqual(Signature)) throw new InvalidDataException("Nieprawidlowa sygnatura pliku migawki.");
        var version = reader.ReadUInt16();
        if (version != CurrentVersion) throw new InvalidDataException($"Nieobslugiwana wersja pliku migawki: {version}.");
        var machineKey = reader.ReadString();
        if (string.IsNullOrWhiteSpace(machineKey)) throw new InvalidDataException("Plik migawki nie zawiera klucza maszyny.");
        if (expectedMachineKey is not null && !string.Equals(machineKey, expectedMachineKey, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Migawka jest przeznaczona dla maszyny '{machineKey}', a aktywna maszyna to '{expectedMachineKey}'.");
        var sectionCount = reader.ReadInt32();
        if (sectionCount is < 0 or > MaxSections) throw new InvalidDataException("Nieprawidlowa liczba sekcji migawki.");

        var sections = new Dictionary<string, byte[]>(sectionCount, StringComparer.Ordinal);
        for (var index = 0; index < sectionCount; index++)
        {
            var name = reader.ReadString();
            var length = reader.ReadInt32();
            if (string.IsNullOrWhiteSpace(name) || length < 0 || length > stream.Length - stream.Position)
                throw new InvalidDataException("Nieprawidlowa sekcja migawki.");
            if (!sections.TryAdd(name, reader.ReadBytes(length))) throw new InvalidDataException($"Powtorzona sekcja migawki: {name}.");
        }
        if (stream.Position != stream.Length) throw new InvalidDataException("Plik migawki zawiera nadmiarowe dane.");
        return new MachineSnapshot(machineKey, version, sections);
    }

    public static void Write(string path, MachineSnapshot snapshot) => File.WriteAllBytes(path, Serialize(snapshot));

    public static MachineSnapshot Read(string path, string? expectedMachineKey = null) => Parse(File.ReadAllBytes(path), expectedMachineKey);

    private static uint ComputeCrc32(ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var value in data)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
        }
        return ~crc;
    }
}
