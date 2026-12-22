namespace WpfApp4.Emu.Abstractions.Media;

/// <summary>
/// Lokalny magazyn obrazów nośników: <c>images/&lt;maszyna&gt;/</c>. Obrazy nie są częścią repozytorium,
/// dlatego katalog jest odnajdywany obok <c>roms/</c> albo tworzony przy pierwszym użyciu.
/// </summary>
public sealed class ImageLibrary
{
    /// <summary>Domyślna nazwa katalogu z obrazami, względna wobec katalogu aplikacji lub repozytorium.</summary>
    public const string DefaultDirectoryName = "images";

    public ImageLibrary(string rootDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        RootDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootDirectory));
    }

    /// <summary>Katalog główny obrazów (wspólny dla wszystkich maszyn).</summary>
    public string RootDirectory { get; }

    /// <summary>
    /// Odnajduje katalog obrazów: ścieżkę bezwzględną używa bez zmian, a nazwę względną szuka
    /// w katalogu aplikacji i katalogach nadrzędnych (tak jak firmware w <c>roms/</c>).
    /// </summary>
    public static ImageLibrary Discover(string? configuredDirectory = null)
    {
        var directory = string.IsNullOrWhiteSpace(configuredDirectory) ? DefaultDirectoryName : configuredDirectory;
        if (Path.IsPathRooted(directory)) return new ImageLibrary(directory);
        foreach (var startDirectory in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
        {
            for (var current = new DirectoryInfo(startDirectory); current is not null; current = current.Parent)
            {
                var candidate = Path.Combine(current.FullName, directory);
                if (Directory.Exists(candidate)) return new ImageLibrary(candidate);
            }
        }
        return new ImageLibrary(Path.Combine(AppContext.BaseDirectory, directory));
    }

    /// <summary>Katalog nośników wybranej maszyny, np. <c>images/ibm-pc-5150</c>.</summary>
    public string MachineDirectory(string machineKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(machineKey);
        return Path.Combine(RootDirectory, MachineFolder(machineKey));
    }

    /// <summary>Katalog nośników wybranej maszyny; tworzy go, gdy jeszcze nie istnieje (np. dla okna wyboru pliku).</summary>
    public string EnsureMachineDirectory(string machineKey)
    {
        var directory = MachineDirectory(machineKey);
        Directory.CreateDirectory(directory);
        return directory;
    }

    /// <summary>Katalog główny obrazów; tworzy go, gdy jeszcze nie istnieje.</summary>
    public string EnsureRootDirectory()
    {
        Directory.CreateDirectory(RootDirectory);
        return RootDirectory;
    }

    /// <summary>Ścieżka względna wobec katalogu obrazów; ścieżki bezwzględne pozostają bez zmian.</summary>
    public string Resolve(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return Path.IsPathRooted(path)
            ? path
            : Path.Combine(RootDirectory, path.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar));
    }

    /// <summary>
    /// Ścieżka obrazu maszyny: bezwzględna bez zmian; względna jest szukana najpierw w <c>images/&lt;maszyna&gt;/</c>,
    /// potem w katalogu głównym (zapis <c>maszyna/plik.img</c>). Gdy plik nie istnieje, wraca ścieżka w katalogu maszyny,
    /// czyli tam, gdzie użytkownik powinien go położyć.
    /// </summary>
    public string Resolve(string machineKey, string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (Path.IsPathRooted(path)) return path;
        var relative = path.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
        var inMachine = Path.Combine(MachineDirectory(machineKey), relative);
        if (File.Exists(inMachine)) return inMachine;
        var inRoot = Path.Combine(RootDirectory, relative);
        return File.Exists(inRoot) ? inRoot : inMachine;
    }

    /// <summary>Podkatalog maszyny; profile tej samej rodziny współdzielą nośniki.</summary>
    public static string MachineFolder(string machineKey) => machineKey switch
    {
        "pet-2001-8k" or "pet-2001-16k" or "pet-2001-32k" or "pet-4000-16k" or "pet-4000-32k"
            or "pet-8000-32k" or "pet-8000-96k" => "pet",
        "superpet-sp9000" => "superpet",
        "ibm-pc-5160" or "ibm-ps2-25" or "ibm-ps2-30" or "ibm-ps2-30-286" or "ibm-ps2-50" or "ibm-ps2-60" => "ibm-pc-5150",
        "cpm-8080" or "cpm-z80" => "cpm",
        "msx1" => "msx",
        _ => machineKey
    };
}
