using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Devices.Printers;

public sealed record PrinterHostStatus(string ProfileId, string Name, int BytesReceived, bool Overflowed);

/// <summary>Machine-independent printer selection and job capture; the machine supplies only its attach/detach callback.</summary>
public sealed class PrinterHost : IDisposable
{
    private readonly Lock _sync = new();
    private readonly PrinterTransport _transport;
    private readonly Action<PrinterProfile?, PrintCapture?> _attach;
    private readonly Func<IPrintInputFilter>? _inputFilterFactory;
    private readonly Func<PrinterProfile, PrintCapture, IReadOnlyList<PrintoutPage>>? _render;
    private PrinterProfile? _profile;
    private PrintCapture? _capture;
    private bool _disposed;

    public PrinterHost(PrinterTransport transport, Action<PrinterProfile?, PrintCapture?> attach,
        Func<IPrintInputFilter>? inputFilterFactory = null,
        Func<PrinterProfile, PrintCapture, IReadOnlyList<PrintoutPage>>? render = null)
    {
        _transport = transport;
        _attach = attach ?? throw new ArgumentNullException(nameof(attach));
        _inputFilterFactory = inputFilterFactory;
        _render = render;
    }

    public event Action? Changed;

    public PrinterProfile? Profile { get { lock (_sync) return _profile; } }

    public PrintCapture? Capture { get { lock (_sync) return _capture; } }

    public PrinterHostStatus? Status
    {
        get
        {
            lock (_sync)
                return _profile is null || _capture is null
                    ? null
                    : new PrinterHostStatus(_profile.Id, _profile.Name, _capture.Count, _capture.Overflowed);
        }
    }

    public bool SetPrinter(string? profileId)
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            PrinterProfile? profile = profileId is null ? null : PrinterProfiles.Find(profileId);
            if (profileId is not null && (profile is null || !profile.Transports.Contains(_transport))) return false;
            if (_capture is not null) _capture.Changed -= OnCaptureChanged;
            if (_profile is not null) _attach(null, null);
            _profile = profile;
            _capture = profile is null ? null : new PrintCapture();
            if (_profile is not null)
            {
                _capture!.Changed += OnCaptureChanged;
                _attach(_profile, _capture);
            }
        }
        Changed?.Invoke();
        return true;
    }

    public IReadOnlyList<PrintoutPage> RenderPrintout()
    {
        PrinterProfile? profile;
        PrintCapture? capture;
        lock (_sync) (profile, capture) = (_profile, _capture);
        return profile is null || capture is null || capture.Count == 0
            ? []
            : _render?.Invoke(profile, capture) ?? capture.RenderPages(profile, filter: _inputFilterFactory?.Invoke());
    }

    public byte[] RawPrintout() => Capture?.ToArray() ?? [];

    public void Clear()
    {
        Capture?.Clear();
        Changed?.Invoke();
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            if (_capture is not null) _capture.Changed -= OnCaptureChanged;
            if (_profile is not null) _attach(null, null);
            _profile = null;
            _capture = null;
            _disposed = true;
        }
        Changed?.Invoke();
    }

    private void OnCaptureChanged() => Changed?.Invoke();
}
