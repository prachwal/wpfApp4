namespace WpfApp4.Emu.Machines.Firmware;

public interface IRomProvider<in TRequest, out TResult>
{
    TResult Load(TRequest request);
}

public abstract class RomProvider<TRequest, TResult> : IRomProvider<TRequest, TResult>
{
    public abstract TResult Load(TRequest request);

    protected static string? FindFirst(string directory, IEnumerable<string> names) =>
        names.Select(name => Path.Combine(directory, name)).FirstOrDefault(File.Exists);
}
