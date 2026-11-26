namespace WpfApp4.Services;

public interface IDispatcherService
{
    bool CheckAccess();

    Task InvokeAsync(Action action);

    Task InvokeAsync(Func<Task> asyncAction);
}
