using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

public sealed partial class WorkspaceViewModel : ViewModelBase
{
    private readonly ILocalizationService _localizationService;

    public WorkspaceViewModel(ILocalizationService localizationService)
    {
        ArgumentNullException.ThrowIfNull(localizationService);
        _localizationService = localizationService;

        Items = [];
        Items.CollectionChanged += OnItemsCollectionChanged;

        AddSeedItem(_localizationService.GetString("Workspace_SeedItem1"), isCompleted: true);
        AddSeedItem(_localizationService.GetString("Workspace_SeedItem2"), isCompleted: false);
        AddSeedItem(_localizationService.GetString("Workspace_SeedItem3"), isCompleted: false);

        _localizationService.LanguageChanged += OnLanguageChanged;
    }

    public ILocalizationService Loc => _localizationService;

    public override string Title => _localizationService.GetString("Workspace_Title");

    public ObservableCollection<WorkspaceItem> Items { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddItemCommand))]
    public partial string NewItemTitle { get; set; } = string.Empty;

    public int TotalCount => Items.Count;

    public int CompletedCount => Items.Count(item => item.IsCompleted);

    public string SummaryText => _localizationService.Format("Workspace_SummaryFormat", CompletedCount, TotalCount);

    [RelayCommand(CanExecute = nameof(CanAddItem))]
    private void AddItem()
    {
        Items.Add(new WorkspaceItem(NewItemTitle));
        NewItemTitle = string.Empty;
    }

    private bool CanAddItem() => !string.IsNullOrWhiteSpace(NewItemTitle);

    [RelayCommand]
    private void RemoveItem(WorkspaceItem? item)
    {
        if (item is not null)
        {
            Items.Remove(item);
        }
    }

    [RelayCommand(CanExecute = nameof(CanClearCompleted))]
    private void ClearCompleted()
    {
        List<WorkspaceItem> completed = [.. Items.Where(item => item.IsCompleted)];
        foreach (WorkspaceItem item in completed)
        {
            Items.Remove(item);
        }
    }

    private bool CanClearCompleted() => Items.Any(item => item.IsCompleted);

    private void AddSeedItem(string title, bool isCompleted)
    {
        Items.Add(new WorkspaceItem(title, isCompleted));
    }

    private void OnItemsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
        {
            foreach (WorkspaceItem oldItem in e.OldItems)
            {
                oldItem.PropertyChanged -= OnItemPropertyChanged;
            }
        }

        if (e.NewItems is not null)
        {
            foreach (WorkspaceItem newItem in e.NewItems)
            {
                newItem.PropertyChanged += OnItemPropertyChanged;
            }
        }

        NotifySummaryChanged();
    }

    private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WorkspaceItem.IsCompleted))
        {
            NotifySummaryChanged();
        }
    }

    private void OnLanguageChanged(object? sender, CultureInfo culture)
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(SummaryText));
    }

    private void NotifySummaryChanged()
    {
        OnPropertyChanged(nameof(TotalCount));
        OnPropertyChanged(nameof(CompletedCount));
        OnPropertyChanged(nameof(SummaryText));
        ClearCompletedCommand.NotifyCanExecuteChanged();
    }
}
