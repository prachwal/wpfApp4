using System.Drawing;
using WinForms = System.Windows.Forms;

namespace WpfApp4.Services;

public sealed class TrayIconService : ITrayIconService
{
    private WinForms.NotifyIcon? _notifyIcon;
    private WinForms.ContextMenuStrip? _contextMenu;
    private WinForms.ToolStripMenuItem? _showMenuItem;
    private WinForms.ToolStripMenuItem? _exitMenuItem;
    private string _tooltip = "WpfApp4";
    private string _showLabel = "Show";
    private string _exitLabel = "Exit";
    private bool _disposed;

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
        }
    }

    public void Hide()
    {
        if (_disposed || _notifyIcon is null)
        {
            return;
        }

        _notifyIcon.Visible = false;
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
        ShowRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnExitClicked(object? sender, EventArgs e)
    {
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
}
