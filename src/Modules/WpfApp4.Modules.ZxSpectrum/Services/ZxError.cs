using System.IO;

namespace WpfApp4.Modules.ZxSpectrum.Services;

/// <summary>
/// A failure the UI shows in the user's language: a resource key and its format arguments. An argument may
/// itself be a <see cref="ZxError"/>. <see cref="Detail"/> is the technical text, meant for the log only.
/// </summary>
public sealed record ZxError(string Key, params object[] Args)
{
    public string? Detail { get; init; }

    /// <param name="invalidContentKey">The reason when the file was read but its content was not accepted.</param>
    public static ZxError From(Exception exception, string? path, string invalidContentKey)
    {
        ArgumentNullException.ThrowIfNull(exception);
        if (exception is ZxException known)
        {
            return known.Error;
        }

        string key = exception switch
        {
            FileNotFoundException or DirectoryNotFoundException => "Zx_ErrorFileNotFound",
            UnauthorizedAccessException => "Zx_ErrorAccessDenied",
            IOException => "Zx_ErrorFileIo",
            _ => invalidContentKey,
        };

        return new ZxError(key, Path.GetFileName(path) ?? string.Empty) { Detail = exception.Message };
    }
}

/// <summary>A session operation that cannot be done, with a reason the UI can translate.</summary>
public sealed class ZxException(ZxError error)
    : InvalidOperationException($"{error?.Key}: {string.Join(", ", error?.Args ?? [])}")
{
    public ZxError Error { get; } = error!;
}
