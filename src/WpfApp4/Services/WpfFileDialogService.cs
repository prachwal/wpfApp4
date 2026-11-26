using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace WpfApp4.Services;

public sealed class WpfFileDialogService : IFileDialogService
{
    public string? LastDirectory { get; private set; }

    public string? OpenFile(string? title = null, string? filter = null, string? initialDirectory = null)
    {
        OpenFileDialog dialog = new()
        {
            Title = title ?? string.Empty,
            Filter = filter ?? string.Empty,
            InitialDirectory = ResolveInitialDirectory(initialDirectory),
            Multiselect = false
        };

        bool? result = ShowDialog(dialog);
        if (result != true || string.IsNullOrWhiteSpace(dialog.FileName))
        {
            return null;
        }

        UpdateLastDirectoryFromFile(dialog.FileName);
        return dialog.FileName;
    }

    public IReadOnlyList<string> OpenFiles(string? title = null, string? filter = null, string? initialDirectory = null)
    {
        OpenFileDialog dialog = new()
        {
            Title = title ?? string.Empty,
            Filter = filter ?? string.Empty,
            InitialDirectory = ResolveInitialDirectory(initialDirectory),
            Multiselect = true
        };

        bool? result = ShowDialog(dialog);
        if (result != true || dialog.FileNames.Length == 0)
        {
            return [];
        }

        UpdateLastDirectoryFromFile(dialog.FileNames[0]);
        return dialog.FileNames;
    }

    public string? SaveFile(
        string? title = null,
        string? filter = null,
        string? defaultFileName = null,
        string? defaultExtension = null,
        string? initialDirectory = null)
    {
        SaveFileDialog dialog = new()
        {
            Title = title ?? string.Empty,
            Filter = filter ?? string.Empty,
            FileName = defaultFileName ?? string.Empty,
            DefaultExt = defaultExtension ?? string.Empty,
            InitialDirectory = ResolveInitialDirectory(initialDirectory)
        };

        bool? result = ShowDialog(dialog);
        if (result != true || string.IsNullOrWhiteSpace(dialog.FileName))
        {
            return null;
        }

        UpdateLastDirectoryFromFile(dialog.FileName);
        return dialog.FileName;
    }

    public string? OpenFolder(string? title = null, string? initialDirectory = null)
    {
        OpenFolderDialog dialog = new()
        {
            Title = title ?? string.Empty,
            InitialDirectory = ResolveInitialDirectory(initialDirectory),
            Multiselect = false
        };

        Window? owner = GetActiveOwner();
        bool? result = owner is not null ? dialog.ShowDialog(owner) : dialog.ShowDialog();
        if (result != true || string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            return null;
        }

        LastDirectory = dialog.FolderName;
        return dialog.FolderName;
    }

    private string ResolveInitialDirectory(string? initialDirectory)
    {
        if (!string.IsNullOrWhiteSpace(initialDirectory) && Directory.Exists(initialDirectory))
        {
            return initialDirectory;
        }

        if (!string.IsNullOrWhiteSpace(LastDirectory) && Directory.Exists(LastDirectory))
        {
            return LastDirectory;
        }

        return string.Empty;
    }

    private void UpdateLastDirectoryFromFile(string filePath)
    {
        string? directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            LastDirectory = directory;
        }
    }

    private static bool? ShowDialog(CommonDialog dialog)
    {
        Window? owner = GetActiveOwner();
        return owner is not null ? dialog.ShowDialog(owner) : dialog.ShowDialog();
    }

    private static Window? GetActiveOwner()
    {
        Window? mainWindow = Application.Current?.MainWindow;
        return mainWindow is not null && mainWindow.IsVisible ? mainWindow : null;
    }
}
