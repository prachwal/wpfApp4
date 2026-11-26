# WPF & XAML Conventions

- Use 2-space indentation in all `.xaml` files (enforced by `.editorconfig`).
- Register every ViewModel-to-View mapping as a `DataTemplate` inside `src/WpfApp4/Views/ViewTemplates.xaml` rather than instantiating views in C#.
- Always use `{DynamicResource ...}` for Fluent brushes and styles (such as `CardBackgroundFillColorDefaultBrush`, `CardStrokeColorDefaultBrush`, `DividerStrokeColorDefaultBrush`, `AccentButtonStyle`) so runtime `ThemeMode` switches update immediately.
- Use `UpdateSourceTrigger=PropertyChanged` on `TextBox` bindings whose value controls a command's `CanExecute`.
- Do not hardcode light/dark hex colors unless there is an explicit requirement; prefer Fluent theme resources and `Opacity` for secondary text.
- Keep `MainWindow` responsive with `MinWidth`/`MinHeight` and wrap scrollable content views in `ScrollViewer` where appropriate.
