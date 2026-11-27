namespace WpfApp4.Emu.Abstractions.Configuration.Machines;

/// <summary>Zakładki parametrów w oknie konfiguratora: klucze z JSON (<c>board.parameters[].group</c>) i nagłówki w kolejności zakładek.</summary>
public static class ParameterGroup
{
    public const string General = "general";
    public const string Memory = "memory";
    public const string Video = "video";
    public const string Audio = "audio";
    public const string Storage = "storage";
    public const string Advanced = "advanced";

    public static IReadOnlyList<(string Key, string Header)> All { get; } =
    [
        (General, "Ogólne"), (Memory, "Pamięć i zegar"), (Video, "Wideo"),
        (Audio, "Dźwięk"), (Storage, "Napędy i nośniki"), (Advanced, "Zaawansowane")
    ];

    public static bool IsKnown(string key) => All.Any(group => group.Key == key);

    public static string Header(string key) => All.First(group => group.Key == key).Header;

    /// <summary>Grupa parametru: jawna z JSON, inaczej RAM/zegar → pamięć, zestaw ROM → zaawansowane, reszta → ogólne.</summary>
    public static string Of(ParameterSpec spec) => spec.Group ?? spec.Kind switch
    {
        ParameterKind.Ram or ParameterKind.Clock => Memory,
        ParameterKind.RomSet => Advanced,
        _ => spec.Key is "ram" or "clock" ? Memory : General
    };
}
