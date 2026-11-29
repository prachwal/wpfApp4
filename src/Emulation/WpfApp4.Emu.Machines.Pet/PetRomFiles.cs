namespace WpfApp4.Emu.Machines.Pet;

/// <summary>
/// Nazwy plików ROM-ów PET-a i wybór zestawu znaków wg modelu. VICE (<c>src/pet/petmodel.c</c>) przypisuje
/// 2001 zestaw <c>characters-1.901447-08</c> (tylko wielkie litery i grafika), a pozostałym modelom
/// <c>characters-2.901447-10</c> (z małymi literami).
/// </summary>
public static class PetRomFiles
{
    /// <summary>Kandydaci na ROM znaków dla modelu, w kolejności prób (pierwszy istniejący plik wygrywa).</summary>
    public static IReadOnlyList<string> Characters(PetModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return model.Key.StartsWith("pet-2001", StringComparison.Ordinal)
            ? ["pet-characters-1.bin", "characters-1.901447-08.bin", "pet-characters.bin", "characters.901447-08.bin"]
            : ["pet-characters-2.bin", "characters-2.901447-10.bin", "pet-characters.bin", "characters.901447-10.bin"];
    }

    /// <summary>ROM znaków wymagany w obrazie klatki: 8 bajtów na znak, 256 znaków.</summary>
    public const int CharacterRomSize = 0x800;
}
