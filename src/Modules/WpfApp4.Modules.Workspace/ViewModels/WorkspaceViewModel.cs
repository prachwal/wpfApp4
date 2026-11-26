using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

public sealed partial class WorkspaceViewModel : ViewModelBase, IAutoSaveParticipant
{
    private readonly ILocalizationService _localizationService;
    private readonly ILogger<WorkspaceViewModel> _logger;
    private readonly bool _isInitialized;

    public WorkspaceViewModel(ILocalizationService localizationService, ILogger<WorkspaceViewModel> logger)
    {
        ArgumentNullException.ThrowIfNull(localizationService);
        ArgumentNullException.ThrowIfNull(logger);

        _localizationService = localizationService;
        _logger = logger;

        Items = [];
        FilteredItems = [];
        Items.CollectionChanged += OnItemsCollectionChanged;

        AddSeedItem(_localizationService.GetString("Workspace_SeedItem1"), isCompleted: true);
        AddSeedItem(_localizationService.GetString("Workspace_SeedItem2"), isCompleted: false);
        AddSeedItem(_localizationService.GetString("Workspace_SeedItem3"), isCompleted: false);

        _localizationService.LanguageChanged += OnLanguageChanged;
        _isInitialized = true;
        RefreshFilteredItems();
    }

    public ILocalizationService Loc => _localizationService;

    public override string Title => _localizationService.GetString("Workspace_Title");

    public ObservableCollection<WorkspaceItem> Items { get; }

    public ObservableCollection<WorkspaceItem> FilteredItems { get; }

    public bool HasPendingChanges { get; private set; }

    [ObservableProperty]
    public partial DateTimeOffset? LastAutoSavedAt { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddItemCommand))]
    public partial string NewItemTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    public int TotalCount => Items.Count;

    public int CompletedCount => Items.Count(item => item.IsCompleted);

    public bool HasItems => Items.Count > 0;

    public bool HasFilteredItems => FilteredItems.Count > 0;

    public string EmptyTitle => Items.Count == 0
        ? _localizationService.GetString("Workspace_EmptyTitle")
        : _localizationService.GetString("Workspace_EmptySearchTitle");

    public string EmptyDescription => Items.Count == 0
        ? _localizationService.GetString("Workspace_EmptyDescription")
        : _localizationService.GetString("Workspace_EmptySearchDescription");

    public string? EmptyActionText => Items.Count > 0 && !string.IsNullOrWhiteSpace(SearchText)
        ? _localizationService.GetString("Workspace_ClearSearchButton")
        : null;

    public string SummaryText => _localizationService.Format("Workspace_SummaryFormat", CompletedCount, TotalCount);

    /// <summary>
    /// Template placeholder for periodic workspace persistence; replace with actual save logic when adding domain storage.
    /// </summary>
    public Task AutoSaveAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        HasPendingChanges = false;
        LastAutoSavedAt = DateTimeOffset.Now;
        LogWorkspaceAutoSaved(_logger, Items.Count);
        return Task.CompletedTask;
    }

    partial void OnSearchTextChanged(string value)
    {
        RefreshFilteredItems();
    }

    [RelayCommand(CanExecute = nameof(CanAddItem))]
    private void AddItem()
    {
        Items.Add(new WorkspaceItem(NewItemTitle));
        NewItemTitle = string.Empty;
        LogItemAdded(_logger, Items.Count);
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

        LogCompletedCleared(_logger, completed.Count);
    }

    private bool CanClearCompleted() => Items.Any(item => item.IsCompleted);

    [RelayCommand]
    private void ClearSearch()
    {
        SearchText = string.Empty;
    }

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

        if (_isInitialized)
        {
            HasPendingChanges = true;
        }

        RefreshFilteredItems();
        NotifySummaryChanged();
    }

    private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_isInitialized && (e.PropertyName == nameof(WorkspaceItem.IsCompleted) || e.PropertyName == nameof(WorkspaceItem.Title)))
        {
            HasPendingChanges = true;
        }

        if (e.PropertyName == nameof(WorkspaceItem.IsCompleted))
        {
            NotifySummaryChanged();
        }
        else if (e.PropertyName == nameof(WorkspaceItem.Title))
        {
            RefreshFilteredItems();
        }
    }

    private void OnLanguageChanged(object? sender, CultureInfo culture)
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(SummaryText));
        NotifyEmptyStateChanged();
    }

    private void RefreshFilteredItems()
    {
        string query = SearchText.Trim();
        IEnumerable<WorkspaceItem> matches = string.IsNullOrEmpty(query)
            ? Items
            : Items.Where(item => item.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase));

        FilteredItems.Clear();
        foreach (WorkspaceItem item in matches)
        {
            FilteredItems.Add(item);
        }

        NotifyEmptyStateChanged();
    }

    private void NotifyEmptyStateChanged()
    {
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(HasFilteredItems));
        OnPropertyChanged(nameof(EmptyTitle));
        OnPropertyChanged(nameof(EmptyDescription));
        OnPropertyChanged(nameof(EmptyActionText));
    }

    private void NotifySummaryChanged()
    {
        OnPropertyChanged(nameof(TotalCount));
        OnPropertyChanged(nameof(CompletedCount));
        OnPropertyChanged(nameof(SummaryText));
        ClearCompletedCommand.NotifyCanExecuteChanged();
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Workspace item added (TotalCount={TotalCount}).")]
    private static partial void LogItemAdded(ILogger logger, int totalCount);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Cleared {RemovedCount} completed workspace item(s).")]
    private static partial void LogCompletedCleared(ILogger logger, int removedCount);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Workspace auto-saved (ItemCount={ItemCount}).")]
    private static partial void LogWorkspaceAutoSaved(ILogger logger, int itemCount);
}
