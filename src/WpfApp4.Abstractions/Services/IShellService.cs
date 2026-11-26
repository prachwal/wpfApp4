namespace WpfApp4.Services;

public interface IShellService
{
    bool OpenFolder(string folderPath);

    bool SelectFileInExplorer(string filePath);

    bool OpenUrl(string url);
}
