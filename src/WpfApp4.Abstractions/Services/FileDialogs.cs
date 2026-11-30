using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace WpfApp4.Services;

/// <summary>
/// Every file and folder dialog of the application is shown through <see cref="Show"/>. The native dialogs cannot be
/// driven remotely, so the MCP server can give the answer to the next one in advance; that dialog is then not shown.
/// An answer is used once and expires, so it cannot reach a dialog the user opens later.
/// </summary>
public static class FileDialogs
{
    public static readonly TimeSpan AnswerLifetime = TimeSpan.FromSeconds(60);

    private static readonly Lock Sync = new();
    private static PendingAnswer? _pending;

    /// <summary>What happened to the last dialog that took a given answer.</summary>
    public static string? LastOutcome { get; private set; }

    public static bool HasPendingAnswer
    {
        get
        {
            lock (Sync)
            {
                return _pending is { } pending && pending.Expires > DateTime.UtcNow;
            }
        }
    }

    /// <summary>Answers the next dialog with <paramref name="path"/>; null cancels it.</summary>
    public static void AnswerNext(string? path, bool overwrite = false)
    {
        lock (Sync)
        {
            _pending = new PendingAnswer(path, overwrite, DateTime.UtcNow + AnswerLifetime);
            LastOutcome = null;
        }
    }

    public static void Clear()
    {
        lock (Sync)
        {
            _pending = null;
        }
    }

    public static bool Show(CommonItemDialog dialog, Window? owner = null)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        PendingAnswer? answer;
        lock (Sync)
        {
            answer = _pending is { } pending && pending.Expires > DateTime.UtcNow ? pending : null;
            _pending = null;
        }

        if (answer is null)
        {
            return (owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner)) == true;
        }

        string? refusal = Refusal(dialog, answer);
        LastOutcome = $"{dialog.GetType().Name}: {refusal ?? "accepted " + answer.Path}";
        if (refusal is not null)
        {
            return false;
        }

        if (dialog is OpenFolderDialog folder)
        {
            folder.FolderName = answer.Path!;
        }
        else
        {
            ((FileDialog)dialog).FileName = answer.Path!;
        }

        return true;
    }

    // What the real dialog would not let the user confirm.
    private static string? Refusal(CommonItemDialog dialog, PendingAnswer answer) => (dialog, answer.Path) switch
    {
        (_, null) => "cancelled",
        (_, { } path) when !Path.IsPathFullyQualified(path) => "refused: the path must be absolute",
        (OpenFolderDialog, { } path) when !Directory.Exists(path) => "refused: no such folder",
        (OpenFileDialog, { } path) when !File.Exists(path) => "refused: no such file",
        (SaveFileDialog save, { } path) when save.OverwritePrompt && File.Exists(path) && !answer.Overwrite =>
            "refused: the file exists; pass overwrite",
        (SaveFileDialog, { } path) when !Directory.Exists(Path.GetDirectoryName(path)) => "refused: no such folder",
        _ => null,
    };

    private sealed record PendingAnswer(string? Path, bool Overwrite, DateTime Expires);
}
