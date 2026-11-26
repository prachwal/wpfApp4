# WPF & XAML Rules

- Indent `.xaml` with 2 spaces.
- Map ViewModels to Views in `src/WpfApp4/Views/ViewTemplates.xaml` (`DataTemplate`).
- Use `{DynamicResource ...}` for all Fluent theme brushes/styles; avoid hardcoded light/dark hex colors.
- Bind user-facing text through `ILocalizationService` (`Loc[...]`) and keep `Resources/Strings.resx` (`en-US`) + `Resources/Strings.pl.resx` (`pl-PL`) in sync.
- Use `UpdateSourceTrigger=PropertyChanged` when `TextBox` input controls `CanExecute` or live validation.
