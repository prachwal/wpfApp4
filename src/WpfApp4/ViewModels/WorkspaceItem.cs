using CommunityToolkit.Mvvm.ComponentModel;

namespace WpfApp4.ViewModels;

public sealed partial class WorkspaceItem : ObservableObject
{
    public WorkspaceItem(string title, bool isCompleted = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);

        Title = title.Trim();
        IsCompleted = isCompleted;
        CreatedAt = DateTimeOffset.Now;
    }

    public string Title { get; }

    public DateTimeOffset CreatedAt { get; }

    [ObservableProperty]
    public partial bool IsCompleted { get; set; }
}
