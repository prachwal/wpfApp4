namespace WpfApp4.Services;

public interface IConfirmNavigation
{
    Task<bool> CanNavigateFromAsync();
}
