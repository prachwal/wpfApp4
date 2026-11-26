using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

public sealed partial class DialogViewModel : ObservableObject
{
    private readonly ILocalizationService _localizationService;
    private readonly DialogButtons _buttons;
    private readonly Action<string>? _copyTextAction;
    private readonly Action? _openLogsAction;

    public DialogViewModel(
        DialogRequest request,
        ILocalizationService localizationService,
        Action<string>? copyTextAction = null,
        Action? openLogsAction = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(localizationService);

        _localizationService = localizationService;
        _buttons = request.Buttons;
        _copyTextAction = copyTextAction;
        _openLogsAction = openLogsAction;

        Title = request.Title;
        Message = request.Message;
        Severity = request.Severity;
        Details = string.IsNullOrWhiteSpace(request.Details) ? null : request.Details;
        ShowOpenLogsButton = request.ShowOpenLogsButton;

        SeverityGlyph = Severity switch
        {
            DialogSeverity.Warning => "\uE7BA",
            DialogSeverity.Error => "\uEA39",
            DialogSeverity.Question => "\uE897",
            _ => "\uE946"
        };
    }

    public ILocalizationService Loc => _localizationService;

    public string Title { get; }

    public string Message { get; }

    public DialogSeverity Severity { get; }

    public string SeverityGlyph { get; }

    public string? Details { get; }

    public bool HasDetails => !string.IsNullOrWhiteSpace(Details);

    public bool ShowOpenLogsButton { get; }

    public bool ShowOkButton => _buttons == DialogButtons.Ok;

    public bool ShowYesButton => _buttons is DialogButtons.YesNo or DialogButtons.YesNoCancel;

    public bool ShowNoButton => _buttons is DialogButtons.YesNo or DialogButtons.YesNoCancel;

    public bool ShowCancelButton => _buttons == DialogButtons.YesNoCancel;

    public string CopyDetailsButtonText => IsDetailsCopied
        ? _localizationService.GetString("Dialog_DetailsCopiedButton")
        : _localizationService.GetString("Dialog_CopyDetailsButton");

    [ObservableProperty]
    public partial bool IsDetailsExpanded { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CopyDetailsButtonText))]
    public partial bool IsDetailsCopied { get; set; }

    [ObservableProperty]
    public partial DialogResult? SelectedDialogResult { get; set; }

    [RelayCommand]
    private void Ok() => SelectedDialogResult = DialogResult.Ok;

    [RelayCommand]
    private void Yes() => SelectedDialogResult = DialogResult.Yes;

    [RelayCommand]
    private void No() => SelectedDialogResult = DialogResult.No;

    [RelayCommand]
    private void Cancel() => SelectedDialogResult = DialogResult.Cancel;

    [RelayCommand(CanExecute = nameof(HasDetails))]
    private void CopyDetails()
    {
        if (string.IsNullOrWhiteSpace(Details))
        {
            return;
        }

        _copyTextAction?.Invoke(Details);
        IsDetailsCopied = true;
    }

    [RelayCommand(CanExecute = nameof(ShowOpenLogsButton))]
    private void OpenLogsFolder()
    {
        _openLogsAction?.Invoke();
    }
}
