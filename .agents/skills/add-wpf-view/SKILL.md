---
name: add-wpf-view
description: >-
  Use this skill when the user asks to add a new screen, page, view, or tab
  to the WpfApp4 WPF application. Guides ViewModel creation, UserControl XAML,
  DataTemplate registration, DI wiring, navigation item registration, and unit tests.
---

# Add a New WPF View to WpfApp4

Follow these steps whenever adding a new ViewModel-first screen to `WpfApp4`.

## Steps

1. **Create the ViewModel** in `src/WpfApp4/ViewModels/<Name>ViewModel.cs`:
   - Inherit from `ViewModelBase` and mark the class `public sealed partial`.
   - Override `Title` and optionally `OnNavigatedTo()` / `OnNavigatedFrom()`.
   - Use `partial` properties with `[ObservableProperty]` and `[RelayCommand]` from `CommunityToolkit.Mvvm`.
   - Inject dependencies via constructor; never access `Application.Current` directly from a ViewModel.

2. **Create the View** in `src/WpfApp4/Views/<Name>View.xaml` and `<Name>View.xaml.cs`:
   - Inherit from `UserControl`.
   - Keep code-behind minimal (`InitializeComponent()` only).
   - Use `{DynamicResource ...}` for Fluent brushes/styles so Light/Dark/System themes work seamlessly.

3. **Register the `DataTemplate`** in `src/WpfApp4/Views/ViewTemplates.xaml`:
   ```xml
   <DataTemplate DataType="{x:Type vm:<Name>ViewModel}">
     <views:<Name>View />
   </DataTemplate>
   ```

4. **Register in DI & Navigation**:
   - Register `<Name>ViewModel` in `App.ConfigureServices` (`src/WpfApp4/App.xaml.cs`).
   - If the view belongs in the left navigation pane, add a `NavigationItem` entry with a Segoe Fluent Icons glyph to `MainWindowViewModel.NavigationItems` (`src/WpfApp4/ViewModels/MainWindowViewModel.cs`).

5. **Add Unit Tests** in `tests/WpfApp4.Tests/`:
   - Test initial state, commands (`Execute` and `CanExecute`), and service interactions.

6. **Verify**:
   ```powershell
   dotnet build WpfApp4.slnx
   dotnet test WpfApp4.slnx
   ```
   Confirm `0` warnings, `0` errors, and all tests passing.
