using System.ComponentModel;
using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Modules.Workspace.Tests;

public sealed class WorkspaceViewModelTests
{
    private sealed class StubLocalizationService : ILocalizationService
    {
        private static readonly Dictionary<string, string> PolishStrings = new(StringComparer.Ordinal)
        {
            ["Workspace_Title"] = "Obszar roboczy",
            ["Workspace_SummaryFormat"] = "Ukończono {0} z {1} elementów",
            ["Workspace_SeedItem1"] = "Skonfiguruj strukturę projektu WPF .NET 10",
            ["Workspace_SeedItem2"] = "Dodaj własne serwisy domenowe i modele danych",
            ["Workspace_SeedItem3"] = "Rozbuduj widoki o docelową funkcjonalność",
            ["Workspace_EmptyTitle"] = "Brak elementów",
            ["Workspace_EmptyDescription"] = "Dodaj nowy element powyżej, aby rozpocząć.",
            ["Workspace_EmptySearchTitle"] = "Brak pasujących elementów",
            ["Workspace_EmptySearchDescription"] = "Zmień frazę wyszukiwania lub wyczyść filtr.",
            ["Workspace_ClearSearchButton"] = "Wyczyść filtr"
        };

        private static readonly Dictionary<string, string> EnglishStrings = new(StringComparer.Ordinal)
        {
            ["Workspace_Title"] = "Workspace",
            ["Workspace_SummaryFormat"] = "Completed {0} of {1} items",
            ["Workspace_SeedItem1"] = "Set up WPF .NET 10 project structure",
            ["Workspace_SeedItem2"] = "Add custom domain services and data models",
            ["Workspace_SeedItem3"] = "Expand views with target functionality",
            ["Workspace_EmptyTitle"] = "No items",
            ["Workspace_EmptyDescription"] = "Add a new item above to get started.",
            ["Workspace_EmptySearchTitle"] = "No matching items",
            ["Workspace_EmptySearchDescription"] = "Try adjusting your search query or clear the filter.",
            ["Workspace_ClearSearchButton"] = "Clear filter"
        };

        public CultureInfo CurrentCulture { get; private set; } = CultureInfo.GetCultureInfo("pl-PL");

        public string this[string key] => GetString(key);

        public event PropertyChangedEventHandler? PropertyChanged;

        public event EventHandler<CultureInfo>? LanguageChanged;

        public string GetString(string key)
        {
            Dictionary<string, string> table = CurrentCulture.Name == "en-US" ? EnglishStrings : PolishStrings;
            return table.TryGetValue(key, out string? value) ? value : key;
        }

        public string Format(string key, params object[] args) =>
            string.Format(CurrentCulture, GetString(key), args);

        public string GetThemeDisplayName(AppTheme theme) => theme.ToString();

        public void SetLanguage(string cultureName)
        {
            CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentCulture)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
            LanguageChanged?.Invoke(this, CurrentCulture);
        }
    }

    [Fact]
    public void WorkspaceViewModel_AddToggleRemoveAndClearCompleted_WorksAsExpected()
    {
        StubLocalizationService localizationService = new();
        WorkspaceViewModel vm = new(localizationService, NullLogger<WorkspaceViewModel>.Instance);
        int initialCount = vm.TotalCount;

        Assert.False(vm.AddItemCommand.CanExecute(null));

        vm.NewItemTitle = "  Nowe zadanie testowe  ";
        Assert.True(vm.AddItemCommand.CanExecute(null));

        vm.AddItemCommand.Execute(null);

        Assert.Equal(string.Empty, vm.NewItemTitle);
        Assert.Equal(initialCount + 1, vm.TotalCount);
        WorkspaceItem added = vm.Items.Last();
        Assert.Equal("Nowe zadanie testowe", added.Title);

        int completedBefore = vm.CompletedCount;
        added.IsCompleted = true;
        Assert.Equal(completedBefore + 1, vm.CompletedCount);

        vm.ClearCompletedCommand.Execute(null);
        Assert.Equal(0, vm.CompletedCount);
        Assert.DoesNotContain(added, vm.Items);
        Assert.False(vm.ClearCompletedCommand.CanExecute(null));
    }

    [Fact]
    public void WorkspaceViewModel_LiveSearchFilter_FiltersItemsAndSupportsClearSearch()
    {
        StubLocalizationService localizationService = new();
        localizationService.SetLanguage("en-US");
        WorkspaceViewModel vm = new(localizationService, NullLogger<WorkspaceViewModel>.Instance);

        Assert.Equal(3, vm.FilteredItems.Count);
        Assert.True(vm.HasFilteredItems);
        Assert.Null(vm.EmptyActionText);

        vm.SearchText = "domain";
        WorkspaceItem singleMatch = Assert.Single(vm.FilteredItems);
        Assert.Contains("domain", singleMatch.Title, StringComparison.OrdinalIgnoreCase);
        Assert.True(vm.HasFilteredItems);

        vm.SearchText = "non-existent-query";
        Assert.Empty(vm.FilteredItems);
        Assert.False(vm.HasFilteredItems);
        Assert.Equal("No matching items", vm.EmptyTitle);
        Assert.Equal("Clear filter", vm.EmptyActionText);

        vm.ClearSearchCommand.Execute(null);
        Assert.Equal(string.Empty, vm.SearchText);
        Assert.Equal(3, vm.FilteredItems.Count);
        Assert.True(vm.HasFilteredItems);

        vm.NewItemTitle = "Another unique item";
        vm.AddItemCommand.Execute(null);
        vm.SearchText = "unique";
        Assert.Single(vm.FilteredItems);
    }

    [Fact]
    public void WorkspaceViewModel_LanguageSwitch_UpdatesTitleAndSummary()
    {
        StubLocalizationService localizationService = new();
        WorkspaceViewModel vm = new(localizationService, NullLogger<WorkspaceViewModel>.Instance);

        Assert.Equal("Obszar roboczy", vm.Title);
        Assert.Equal("Ukończono 1 z 3 elementów", vm.SummaryText);

        localizationService.SetLanguage("en-US");

        Assert.Equal("Workspace", vm.Title);
        Assert.Equal("Completed 1 of 3 items", vm.SummaryText);
    }

    [Fact]
    public async Task WorkspaceViewModel_ImplementsIAutoSaveParticipant()
    {
        StubLocalizationService localizationService = new();
        WorkspaceViewModel vm = new(localizationService, NullLogger<WorkspaceViewModel>.Instance);

        Assert.False(vm.HasPendingChanges);

        vm.NewItemTitle = "Auto-saved task";
        vm.AddItemCommand.Execute(null);
        Assert.True(vm.HasPendingChanges);

        await vm.AutoSaveAsync();
        Assert.False(vm.HasPendingChanges);
        Assert.NotNull(vm.LastAutoSavedAt);

        vm.Items[0].IsCompleted = !vm.Items[0].IsCompleted;
        Assert.True(vm.HasPendingChanges);
    }
}
