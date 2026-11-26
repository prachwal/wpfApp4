using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace WpfApp4.ViewModels;

public sealed partial class WorkspaceViewModel : ViewModelBase
{
    public WorkspaceViewModel()
    {
        Items = [];
        Items.CollectionChanged += OnItemsCollectionChanged;

        AddSeedItem("Skonfiguruj strukturę projektu WPF .NET 10", isCompleted: true);
        AddSeedItem("Dodaj własne serwisy domenowe i modele danych", isCompleted: false);
        AddSeedItem("Rozbuduj widoki o docelową funkcjonalność", isCompleted: false);
    }

    public override string Title => "Obszar roboczy";

    public ObservableCollection<WorkspaceItem> Items { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddItemCommand))]
    public partial string NewItemTitle { get; set; } = string.Empty;

    public int TotalCount => Items.Count;

    public int CompletedCount => Items.Count(item => item.IsCompleted);

    public string SummaryText => $"Ukończono {CompletedCount} z {TotalCount} elementów";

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

    private void NotifySummaryChanged()
    {
        OnPropertyChanged(nameof(TotalCount));
        OnPropertyChanged(nameof(CompletedCount));
        OnPropertyChanged(nameof(SummaryText));
        ClearCompletedCommand.NotifyCanExecuteChanged();
    }
}
