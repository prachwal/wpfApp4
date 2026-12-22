using System.IO;

namespace WpfApp4.Services;

/// <summary>Checks default local ROM paths without opening or validating their contents.</summary>
public static class LocalRomFiles
{
    public static bool Exists(string path) => File.Exists(Path.Combine(AppContext.BaseDirectory, "roms", path));

    /// <summary>For sessions that also search directories above the application.</summary>
    public static bool ExistsInParents(string path, int directories = int.MaxValue)
    {
        string? directory = AppContext.BaseDirectory;
        for (int i = 0; i < directories && directory is not null; i++, directory = Directory.GetParent(directory)?.FullName)
            if (File.Exists(Path.Combine(directory, "roms", path))) return true;
        return false;
    }
}
