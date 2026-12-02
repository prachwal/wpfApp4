using System.Globalization;
using WpfApp4.Emu.Abstractions.Configuration;

namespace WpfApp4.Emu.Abstractions.Configuration.Machines;

/// <summary>
/// Zworkowa część ustawień elementu (<see cref="PlacedComponent.Settings"/>): wybrana opcja zworki, jej wartość i zasoby.
/// Wartość liczbowa: dziesiętnie albo z prefiksem 0x (np. "0x220"). Kod z wpf-app <c>PlacedSettings.cs</c>, bez schematów urządzeń.
/// </summary>
public static class PlacedSettings
{
    /// <summary>Opcja wybrana na zworce: wpis z ustawień, jeśli poprawny; w przeciwnym razie (brak wpisu) wartość domyślna zworki.</summary>
    public static JumperOption Chosen(JumperSpec jumper, IReadOnlyDictionary<string, string>? settings)
    {
        ArgumentNullException.ThrowIfNull(jumper);
        if (settings is not null && settings.TryGetValue(jumper.Key, out var text) && TryParse(text, out var value))
        {
            var match = jumper.Options.FirstOrDefault(option => OptionValue(option) == value);
            if (match is not null) return match;
        }
        return jumper.Options.First(option => option.Value == jumper.Default);
    }

    /// <summary>Wartość liczbowa wybranej opcji zworki <paramref name="key"/> (adres, IRQ albo DMA).</summary>
    public static int Value(ComponentDescriptor card, string key, IReadOnlyDictionary<string, string>? settings)
    {
        ArgumentNullException.ThrowIfNull(card);
        var jumper = card.JumperList.FirstOrDefault(item => string.Equals(item.Key, key, StringComparison.Ordinal))
            ?? throw new ArgumentException($"Card '{card.Id}' has no jumper '{key}'.", nameof(key));
        return OptionValue(Chosen(jumper, settings));
    }

    /// <summary>Zasoby elementu jako roszczenia bez właściciela (walidator go podstawia): stałe zasoby karty i zasoby wybranych zworek.</summary>
    public static IEnumerable<ResourceClaim> Claims(ComponentDescriptor card, PlacedComponent placed)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(placed);
        foreach (var claim in ClaimsOf(card.Resources)) yield return claim;
        foreach (var jumper in card.JumperList)
            foreach (var claim in ClaimsOf(Chosen(jumper, placed.Settings).Resources)) yield return claim;
    }

    /// <summary>Wartość dziesiętna albo szesnastkowa z prefiksem 0x.</summary>
    public static bool TryParse(string text, out int value)
    {
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return int.TryParse(text.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

    internal static int OptionValue(JumperOption option) => TryParse(option.Value, out var value) ? value : -1;

    private static IEnumerable<ResourceClaim> ClaimsOf(ResourceSpec? resources)
    {
        if (resources is null) yield break;
        foreach (var range in resources.Io ?? []) yield return new(string.Empty, ResourceKind.PortRange, range.Start, range.End - range.Start + 1);
        foreach (var range in resources.Memory ?? []) yield return new(string.Empty, ResourceKind.Memory, range.Start, range.End - range.Start + 1);
        if (resources.Irq is { } irq) yield return new(string.Empty, ResourceKind.Irq, irq);
        if (resources.Dma is { } dma) yield return new(string.Empty, ResourceKind.Dma, dma);
    }
}
