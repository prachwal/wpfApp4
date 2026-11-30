using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Tests;

public sealed partial class FileDialogsTests
{
    /// <summary>With an answer pending no dialog is shown, so these run without a window.</summary>
    [Fact]
    public void AnAnswer_IsTakenOnce_AndRefusesWhatTheRealDialogWould()
    {
        string existing = Path.GetTempFileName();
        string fresh = existing + ".new";
        string folder = Path.GetDirectoryName(existing)!;
        try
        {
            OpenFileDialog open = new();
            Assert.True(Show(open, existing));
            Assert.Equal(existing, open.FileName);
            Assert.False(FileDialogs.HasPendingAnswer);

            Assert.False(Show(new OpenFileDialog(), fresh)); // opening needs an existing file
            Assert.False(Show(new OpenFileDialog(), "relative.txt"));
            Assert.False(Show(new OpenFileDialog(), null)); // cancelled
            Assert.False(Show(new SaveFileDialog(), existing)); // would replace a file
            Assert.True(Show(new SaveFileDialog(), existing, overwrite: true));
            Assert.True(Show(new SaveFileDialog(), fresh));
            Assert.True(Show(new SaveFileDialog { OverwritePrompt = false }, existing)); // the application appends to it
            Assert.False(Show(new SaveFileDialog(), Path.Combine(fresh, "no-folder.txt")));
            OpenFolderDialog folders = new();
            Assert.True(Show(folders, folder));
            Assert.Equal(folder, folders.FolderName);
            Assert.False(Show(new OpenFolderDialog(), existing));
            Assert.Contains("refused", FileDialogs.LastOutcome, StringComparison.Ordinal);
        }
        finally
        {
            FileDialogs.Clear();
            File.Delete(existing);
        }

        static bool Show(CommonItemDialog dialog, string? path, bool overwrite = false)
        {
            FileDialogs.AnswerNext(path, overwrite);
            return FileDialogs.Show(dialog);
        }
    }

    /// <summary>A dialog shown directly cannot be driven through MCP.</summary>
    [Fact]
    public void NoSource_ShowsAFileDialogDirectly()
    {
        DirectoryInfo? root = new(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "WpfApp4.slnx")))
        {
            root = root.Parent;
        }

        string[] offenders =
        [
            .. Directory.EnumerateFiles(Path.Combine(root!.FullName, "src"), "*.cs", SearchOption.AllDirectories)
                .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                    && Path.GetFileName(path) != "FileDialogs.cs")
                .Where(path => File.ReadAllText(path) is var text && FileDialogType().IsMatch(text) && text.Contains(".ShowDialog(", StringComparison.Ordinal))
        ];

        Assert.Empty(offenders);
    }

    [GeneratedRegex(@"\b(OpenFileDialog|SaveFileDialog|OpenFolderDialog)\b")]
    private static partial Regex FileDialogType();
}
