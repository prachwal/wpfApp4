namespace WpfApp4.Services;

public interface IDialogService
{
    DialogResult Show(DialogRequest request);

    DialogResult ShowInfo(string title, string message, string? details = null);

    DialogResult ShowWarning(string title, string message, string? details = null);

    DialogResult ShowError(string title, string message, string? details = null, bool showOpenLogsButton = true);

    DialogResult ShowConfirm(string title, string message, bool allowCancel = false);
}
