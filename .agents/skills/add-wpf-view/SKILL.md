---
name: add-wpf-view
description: >-
  Use when adding a new screen, page, view, or tab to WpfApp4.
  Covers ViewModel, UserControl XAML, localization, DataTemplate, DI, navigation, and tests.
---

# Add a WPF View to WpfApp4

1. **ViewModel** (`src/WpfApp4/ViewModels/<Name>ViewModel.cs`): inherit `ViewModelBase`, mark `public sealed partial`, use `partial` `[ObservableProperty]` and `[RelayCommand]`, inject `ILocalizationService` + required services.
2. **Localization**: add keys to `src/WpfApp4/Resources/Strings.resx` (`en-US`) and `src/WpfApp4/Resources/Strings.pl.resx` (`pl-PL`).
3. **View** (`src/WpfApp4/Views/<Name>View.xaml` + `.xaml.cs`): `UserControl`, minimal code-behind (`InitializeComponent()`), `{DynamicResource ...}` for Fluent brushes, bind text via `Loc[...]`.
4. **Wire up**: add `DataTemplate` in `Views/ViewTemplates.xaml`, register in `App.ConfigureServices`, add `NavigationItem` in `MainWindowViewModel` if shown in sidebar.
5. **Tests**: add xUnit tests in `tests/WpfApp4.Tests/` (delegate to `coder` on `flash` when implementing from a plan).
6. **Verify**: `dotnet build WpfApp4.slnx --nologo -v minimal && dotnet test WpfApp4.slnx --no-build --nologo -v minimal` (`0` warnings/errors).
