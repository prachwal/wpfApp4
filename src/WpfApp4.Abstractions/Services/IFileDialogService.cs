namespace WpfApp4.Services;

public interface IFileDialogService
{
    string? LastDirectory { get; }

    string? OpenFile(string? title = null, string? filter = null, string? initialDirectory = null);

    IReadOnlyList<string> OpenFiles(string? title = null, string? filter = null, string? initialDirectory = null);

    string? SaveFile(
        string? title = null,
        string? filter = null,
        string? defaultFileName = null,
        string? defaultExtension = null,
        string? initialDirectory = null);

    string? OpenFolder(string? title = null, string? initialDirectory = null);
}
