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
        return [.. PetConfigurations.RomSet(model).Files.Single(file => file.Role == "characters").Paths.Select(path => Path.GetFileName(path)!)];
    }

    /// <summary>ROM znaków wymagany w obrazie klatki: 8 bajtów na znak, 256 znaków.</summary>
    public const int CharacterRomSize = 0x800;
}
