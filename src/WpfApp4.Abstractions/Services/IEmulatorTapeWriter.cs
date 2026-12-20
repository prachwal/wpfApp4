using System.IO;

namespace WpfApp4.Services;

public static class TapeWaveFile
{
    public static bool Save(string filePath, byte[] wave)
    {
        if (string.IsNullOrWhiteSpace(filePath) || wave.Length <= 44 ||
            !string.Equals(Path.GetExtension(filePath), ".wav", StringComparison.OrdinalIgnoreCase))
            return false;

        try
        {
            using FileStream stream = new(filePath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            stream.Write(wave);
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
        catch (ArgumentException) { return false; }
    }
}
