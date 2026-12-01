namespace WpfApp4.Emu.Devices.Printers;

/// <summary>
/// Accepts chunks of a single print job. Input is spooled to a temporary file;
/// Complete renders the job and transfers ownership of the result to the caller.
/// This is a batch session, not a live IEC device or a live page preview.
/// </summary>
public sealed class PrinterSession : IDisposable
{
    private readonly RenderOptions options;
    private readonly FileStream spool;
    private bool completed;
    private bool disposed;

    public PrinterSession(RenderOptions options)
    {
        this.options = options ?? throw new ArgumentNullException(nameof(options));
        spool = new FileStream(Path.Combine(Path.GetTempPath(), $"c64print-{Guid.NewGuid():N}.spool"),
            FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.DeleteOnClose);
    }

    public void Feed(ReadOnlySpan<byte> bytes)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (completed) throw new InvalidOperationException("This print job is already complete.");
        spool.Write(bytes);
    }

    public RenderResult Complete()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (completed) throw new InvalidOperationException("This print job is already complete.");
        completed = true;
        spool.Position = 0;
        try { return PrinterInterpreter.Render(spool, options); }
        finally { spool.Dispose(); }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        spool.Dispose();
    }
}
