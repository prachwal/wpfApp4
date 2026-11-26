---
name: add-wpf-view
description: >-
  Use when adding a new screen, page, view, or tab to WpfApp4.
  Covers ViewModel, UserControl XAML, localization, DataTemplate, DI, navigation, and tests.
---

# Add a WPF View to WpfApp4

New pages are added as dynamically loaded modules under `src/Modules/WpfApp4.Modules.<Name>` with matching tests under `tests/Modules/WpfApp4.Modules.<Name>.Tests` and registered in `src/WpfApp4/appsettings.json` (`App:Modules:Entries`).

1. **Module & ViewModel** (`src/Modules/WpfApp4.Modules.<Name>/ViewModels/<Name>ViewModel.cs`): reference `WpfApp4.Abstractions` (`<Private>false</Private>`), inherit `ViewModelBase`, mark `public sealed partial`, use `partial` `[ObservableProperty]` and `[RelayCommand]`, inject `ILocalizationService` + required services.
2. **Localization**: add keys to `src/WpfApp4/Resources/Strings.resx` (`en-US`) and `src/WpfApp4/Resources/Strings.pl.resx` (`pl-PL`).
3. **View & Templates** (`src/Modules/WpfApp4.Modules.<Name>/Views/<Name>View.xaml` + `.xaml.cs` + `<Name>Templates.xaml`): `UserControl`, minimal code-behind (`InitializeComponent()`), `{DynamicResource ...}` for Fluent brushes, bind text via `Loc[...]`.
4. **Wire up**: implement `IAppModule` in `<Name>Module.cs`, add `<Name>` project/copy entry in `src/WpfApp4/WpfApp4.csproj`, and add entry under `App:Modules:Entries` in `src/WpfApp4/appsettings.json` + `WpfApp4.slnx`.
5. **Tests**: add focused xUnit tests in `tests/Modules/WpfApp4.Modules.<Name>.Tests/` (referencing only the module + `WpfApp4.Abstractions`, using local stubs instead of `WpfApp4`; add to `WpfApp4.slnx`; delegate to `coder` on `flash` when implementing from a plan).
6. **Verify**: `dotnet build WpfApp4.slnx --nologo -v minimal && dotnet test WpfApp4.slnx --no-build --nologo -v minimal` (`0` warnings/errors).
