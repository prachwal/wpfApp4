namespace WpfApp4.Emu.Machines.Pet;

/// <summary>
/// ROM-y jednego PET-a. BASIC jest jednym obrazem (8 KiB dla BASIC 1/2 od C000h, 12 KiB dla BASIC 4 od B000h),
/// EDIT 2 KiB od E000h, KERNAL 4 KiB od F000h, generator znaków 2 KiB.
/// </summary>
public sealed record PetRomSet(ReadOnlyMemory<byte> Basic, ReadOnlyMemory<byte> Editor, ReadOnlyMemory<byte> Kernal, ReadOnlyMemory<byte> Characters)
{
    public const int EditorSize = 0x800;
    public const int KernalSize = 0x1000;
    public const int CharactersSize = 0x800;

    /// <summary>Sprawdza rozmiary wymagane przez model; zwraca komunikat błędu albo null.</summary>
    public string? Validate(PetModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (Basic.Length != model.BasicSize) return $"ROM BASIC-a musi mieć {model.BasicSize} B ({model.BasicSize / 1024} KiB), otrzymano {Basic.Length} B.";
        if (Editor.Length != EditorSize) return $"ROM EDIT musi mieć 2 KiB, otrzymano {Editor.Length} B.";
        if (Kernal.Length != KernalSize) return $"ROM KERNAL musi mieć 4 KiB, otrzymano {Kernal.Length} B.";
        if (Characters.Length != CharactersSize) return $"Generator znaków musi mieć 2 KiB, otrzymano {Characters.Length} B.";
        return null;
    }

    public bool IsComplete(PetModel model) => Validate(model) is null;

    /// <summary>Łączy dwa obrazy BASIC-a (np. BASIC 2 z C000h i D000h) w jeden, sprawdzając rozmiary.</summary>
    public static byte[] JoinBasic(params ReadOnlyMemory<byte>[] parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        var total = parts.Sum(part => part.Length);
        var joined = new byte[total];
        var offset = 0;
        foreach (var part in parts)
        {
            part.Span.CopyTo(joined.AsSpan(offset));
            offset += part.Length;
        }
        return joined;
    }
}
