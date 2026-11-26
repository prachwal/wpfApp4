using System.Drawing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using WinForms = System.Windows.Forms;

namespace WpfApp4.Services;

public sealed partial class TrayIconService : ITrayIconService
{
    private readonly ILogger<TrayIconService> _logger;
    private WinForms.NotifyIcon? _notifyIcon;
    private WinForms.ContextMenuStrip? _contextMenu;
    private WinForms.ToolStripMenuItem? _showMenuItem;
    private WinForms.ToolStripMenuItem? _exitMenuItem;
    private string _tooltip = "WpfApp4";
    private string _showLabel = "Show";
    private string _exitLabel = "Exit";
    private bool _disposed;

    [ActivatorUtilitiesConstructor]
    public TrayIconService(ILogger<TrayIconService> logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
    }

    public TrayIconService()
        : this(NullLogger<TrayIconService>.Instance)
    {
    }

    public bool IsVisible => _notifyIcon?.Visible ?? false;

    public event EventHandler? ShowRequested;

    public event EventHandler? ExitRequested;

    public void Initialize(string tooltip)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        UpdateTooltip(tooltip);
    }

    public void Show()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        EnsureCreated();
        if (_notifyIcon is not null)
        {
            _notifyIcon.Visible = true;
            LogTrayShown(_logger);
        }
    }

    public void Hide()
    {
        if (_disposed || _notifyIcon is null)
        {
            return;
        }

        _notifyIcon.Visible = false;
        LogTrayHidden(_logger);
    }

    public void UpdateTooltip(string tooltip)
    {
        if (string.IsNullOrWhiteSpace(tooltip))
        {
            return;
        }

        // NotifyIcon.Text is limited to 63 characters in WinForms.
        _tooltip = tooltip.Length > 63 ? tooltip[..63] : tooltip;
        if (_notifyIcon is not null)
        {
            _notifyIcon.Text = _tooltip;
        }
    }

    public void UpdateLabels(string showLabel, string exitLabel)
    {
        if (!string.IsNullOrWhiteSpace(showLabel))
        {
            _showLabel = showLabel;
            if (_showMenuItem is not null)
            {
                _showMenuItem.Text = _showLabel;
            }
        }

        if (!string.IsNullOrWhiteSpace(exitLabel))
        {
            _exitLabel = exitLabel;
            if (_exitMenuItem is not null)
            {
                _exitMenuItem.Text = _exitLabel;
            }
        }
    }

    private void EnsureCreated()
    {
        if (_notifyIcon is not null)
        {
            return;
        }

        _showMenuItem = new WinForms.ToolStripMenuItem(_showLabel);
        _showMenuItem.Click += OnShowClicked;

        _exitMenuItem = new WinForms.ToolStripMenuItem(_exitLabel);
        _exitMenuItem.Click += OnExitClicked;

        _contextMenu = new WinForms.ContextMenuStrip();
        _contextMenu.Items.Add(_showMenuItem);
        _contextMenu.Items.Add(new WinForms.ToolStripSeparator());
        _contextMenu.Items.Add(_exitMenuItem);

        _notifyIcon = new WinForms.NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = _tooltip,
            ContextMenuStrip = _contextMenu,
            Visible = false
        };
        _notifyIcon.DoubleClick += OnShowClicked;
    }

    private void OnShowClicked(object? sender, EventArgs e)
    {
        LogTrayShowRequested(_logger);
        ShowRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnExitClicked(object? sender, EventArgs e)
    {
        LogTrayExitRequested(_logger);
        ExitRequested?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_notifyIcon is not null)
        {
            _notifyIcon.Visible = false;
            _notifyIcon.DoubleClick -= OnShowClicked;
            _notifyIcon.Dispose();
            _notifyIcon = null;
        }

        if (_showMenuItem is not null)
        {
            _showMenuItem.Click -= OnShowClicked;
            _showMenuItem.Dispose();
            _showMenuItem = null;
        }

        if (_exitMenuItem is not null)
        {
            _exitMenuItem.Click -= OnExitClicked;
            _exitMenuItem.Dispose();
            _exitMenuItem = null;
        }

        _contextMenu?.Dispose();
        _contextMenu = null;
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Tray icon shown.")]
    private static partial void LogTrayShown(ILogger logger);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Tray icon hidden.")]
    private static partial void LogTrayHidden(ILogger logger);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Tray icon restore window requested.")]
    private static partial void LogTrayShowRequested(ILogger logger);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Tray icon exit requested.")]
    private static partial void LogTrayExitRequested(ILogger logger);
}
