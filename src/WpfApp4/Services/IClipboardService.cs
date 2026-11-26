namespace WpfApp4.Services;

public interface IClipboardService
{
    void SetText(string text);

    string? GetText();

    bool ContainsText();
}
