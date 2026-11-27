using System.IO;

namespace WpfApp4.Services;

/// <summary>
/// Resolves the local git-ignored <c>samples/</c> directory (and optional subfolder such as
/// <c>music</c>, <c>media</c>, or <c>c64</c>) by walking up from <see cref="AppContext.BaseDirectory"/>.
/// </summary>
public static class SampleDirectoryLocator
{
    public static string? Resolve(string? subFolder = null)
    {
        string? dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8 && !string.IsNullOrEmpty(dir); i++)
        {
            string samplesRoot = Path.Combine(dir, "samples");
            if (Directory.Exists(samplesRoot))
            {
                if (!string.IsNullOrWhiteSpace(subFolder))
                {
                    string sub = Path.Combine(samplesRoot, subFolder);
                    if (Directory.Exists(sub))
                    {
                        return sub;
                    }
                }

                return samplesRoot;
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        return null;
    }
}
