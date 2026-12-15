using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Controls;

public enum DriveFace { Generic, Floppy, HardDisk, Optical, Cassette, Cartridge }

/// <summary>
/// Lightweight drive bay tile showing drive caption, media slot indicator, activity LED (<see cref="DriveActivity"/>),
/// mounted media name, optional writable toggle, insert/eject actions, and file drag-and-drop support.
/// Uses bound commands (which open <c>FileDialogs.Show</c> in the view model) with no internal timers or <c>ShowDialog()</c>.
/// </summary>
public class DriveTile : Control
{
    public static readonly DependencyProperty FaceProperty = DependencyProperty.Register(
        nameof(Face), typeof(DriveFace), typeof(DriveTile), new PropertyMetadata(DriveFace.Generic));

    public DriveFace Face
    {
        get => (DriveFace)GetValue(FaceProperty);
        set => SetValue(FaceProperty, value);
    }

    public static readonly DependencyProperty IsMovingProperty = DependencyProperty.Register(
        nameof(IsMoving), typeof(bool), typeof(DriveTile), new PropertyMetadata(false));

    public bool IsMoving
    {
        get => (bool)GetValue(IsMovingProperty);
        set => SetValue(IsMovingProperty, value);
    }

    public static readonly DependencyProperty CaptionProperty = DependencyProperty.Register(
        nameof(Caption), typeof(string), typeof(DriveTile), new PropertyMetadata(null));

    public static readonly DependencyProperty MediaTextProperty = DependencyProperty.Register(
        nameof(MediaText), typeof(string), typeof(DriveTile), new PropertyMetadata(null));

    public static readonly DependencyProperty HasMediaProperty = DependencyProperty.Register(
        nameof(HasMedia), typeof(bool), typeof(DriveTile), new PropertyMetadata(false));

    public static readonly DependencyProperty ActivityProperty = DependencyProperty.Register(
        nameof(Activity), typeof(DriveActivity), typeof(DriveTile), new PropertyMetadata(DriveActivity.Idle));

    public static readonly DependencyProperty IsWritableProperty = DependencyProperty.Register(
        nameof(IsWritable),
        typeof(bool),
        typeof(DriveTile),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    public static readonly DependencyProperty CanWriteProperty = DependencyProperty.Register(
        nameof(CanWrite), typeof(bool), typeof(DriveTile), new PropertyMetadata(true));

    public static readonly DependencyProperty ShowWritableCheckBoxProperty = DependencyProperty.Register(
        nameof(ShowWritableCheckBox), typeof(bool), typeof(DriveTile), new PropertyMetadata(true));

    public static readonly DependencyProperty IsReadOnlyModeProperty = DependencyProperty.Register(
        nameof(IsReadOnlyMode), typeof(bool), typeof(DriveTile), new PropertyMetadata(false));

    public static readonly DependencyProperty InsertCommandProperty = DependencyProperty.Register(
        nameof(InsertCommand), typeof(ICommand), typeof(DriveTile), new PropertyMetadata(null));

    public static readonly DependencyProperty EjectCommandProperty = DependencyProperty.Register(
        nameof(EjectCommand), typeof(ICommand), typeof(DriveTile), new PropertyMetadata(null));

    public static readonly DependencyProperty FileDropCommandProperty = DependencyProperty.Register(
        nameof(FileDropCommand), typeof(ICommand), typeof(DriveTile), new PropertyMetadata(null));

    public static readonly DependencyProperty FaceAutomationIdProperty = DependencyProperty.Register(
        nameof(FaceAutomationId), typeof(string), typeof(DriveTile), new PropertyMetadata(null));

    public static readonly DependencyProperty LedAutomationIdProperty = DependencyProperty.Register(
        nameof(LedAutomationId), typeof(string), typeof(DriveTile), new PropertyMetadata(null));

    public static readonly DependencyProperty TextAutomationIdProperty = DependencyProperty.Register(
        nameof(TextAutomationId), typeof(string), typeof(DriveTile), new PropertyMetadata(null));

    public static readonly DependencyProperty InsertAutomationIdProperty = DependencyProperty.Register(
        nameof(InsertAutomationId), typeof(string), typeof(DriveTile), new PropertyMetadata(null));

    public static readonly DependencyProperty EjectAutomationIdProperty = DependencyProperty.Register(
        nameof(EjectAutomationId), typeof(string), typeof(DriveTile), new PropertyMetadata(null));

    public static readonly DependencyProperty WritableAutomationIdProperty = DependencyProperty.Register(
        nameof(WritableAutomationId), typeof(string), typeof(DriveTile), new PropertyMetadata(null));

    public static readonly DependencyProperty InsertButtonTextProperty = DependencyProperty.Register(
        nameof(InsertButtonText), typeof(string), typeof(DriveTile), new PropertyMetadata(null));

    public static readonly DependencyProperty EjectButtonTextProperty = DependencyProperty.Register(
        nameof(EjectButtonText), typeof(string), typeof(DriveTile), new PropertyMetadata(null));

    public static readonly DependencyProperty WritableTextProperty = DependencyProperty.Register(
        nameof(WritableText), typeof(string), typeof(DriveTile), new PropertyMetadata(null));

    public static readonly DependencyProperty NoMediaTextProperty = DependencyProperty.Register(
        nameof(NoMediaText), typeof(string), typeof(DriveTile), new PropertyMetadata(null));

    static DriveTile()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(DriveTile), new FrameworkPropertyMetadata(typeof(DriveTile)));
        AllowDropProperty.OverrideMetadata(typeof(DriveTile), new FrameworkPropertyMetadata(true));
    }

    public string? Caption
    {
        get => (string?)GetValue(CaptionProperty);
        set => SetValue(CaptionProperty, value);
    }

    public string? MediaText
    {
        get => (string?)GetValue(MediaTextProperty);
        set => SetValue(MediaTextProperty, value);
    }

    public bool HasMedia
    {
        get => (bool)GetValue(HasMediaProperty);
        set => SetValue(HasMediaProperty, value);
    }

    public DriveActivity Activity
    {
        get => (DriveActivity)GetValue(ActivityProperty);
        set => SetValue(ActivityProperty, value);
    }

    public bool IsWritable
    {
        get => (bool)GetValue(IsWritableProperty);
        set => SetValue(IsWritableProperty, value);
    }

    public bool CanWrite
    {
        get => (bool)GetValue(CanWriteProperty);
        set => SetValue(CanWriteProperty, value);
    }

    public bool ShowWritableCheckBox
    {
        get => (bool)GetValue(ShowWritableCheckBoxProperty);
        set => SetValue(ShowWritableCheckBoxProperty, value);
    }

    public bool IsReadOnlyMode
    {
        get => (bool)GetValue(IsReadOnlyModeProperty);
        set => SetValue(IsReadOnlyModeProperty, value);
    }

    public ICommand? InsertCommand
    {
        get => (ICommand?)GetValue(InsertCommandProperty);
        set => SetValue(InsertCommandProperty, value);
    }

    public ICommand? EjectCommand
    {
        get => (ICommand?)GetValue(EjectCommandProperty);
        set => SetValue(EjectCommandProperty, value);
    }

    public ICommand? FileDropCommand
    {
        get => (ICommand?)GetValue(FileDropCommandProperty);
        set => SetValue(FileDropCommandProperty, value);
    }

    public string? FaceAutomationId
    {
        get => (string?)GetValue(FaceAutomationIdProperty);
        set => SetValue(FaceAutomationIdProperty, value);
    }

    public string? LedAutomationId
    {
        get => (string?)GetValue(LedAutomationIdProperty);
        set => SetValue(LedAutomationIdProperty, value);
    }

    public string? TextAutomationId
    {
        get => (string?)GetValue(TextAutomationIdProperty);
        set => SetValue(TextAutomationIdProperty, value);
    }

    public string? InsertAutomationId
    {
        get => (string?)GetValue(InsertAutomationIdProperty);
        set => SetValue(InsertAutomationIdProperty, value);
    }

    public string? EjectAutomationId
    {
        get => (string?)GetValue(EjectAutomationIdProperty);
        set => SetValue(EjectAutomationIdProperty, value);
    }

    public string? WritableAutomationId
    {
        get => (string?)GetValue(WritableAutomationIdProperty);
        set => SetValue(WritableAutomationIdProperty, value);
    }

    public string? InsertButtonText
    {
        get => (string?)GetValue(InsertButtonTextProperty);
        set => SetValue(InsertButtonTextProperty, value);
    }

    public string? EjectButtonText
    {
        get => (string?)GetValue(EjectButtonTextProperty);
        set => SetValue(EjectButtonTextProperty, value);
    }

    public string? WritableText
    {
        get => (string?)GetValue(WritableTextProperty);
        set => SetValue(WritableTextProperty, value);
    }

    public string? NoMediaText
    {
        get => (string?)GetValue(NoMediaTextProperty);
        set => SetValue(NoMediaTextProperty, value);
    }

    protected override void OnDragOver(DragEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnDragOver(e);

        if (TryGetDroppedFile(e, out string? filePath) && FileDropCommand?.CanExecute(filePath) == true)
        {
            e.Effects = DragDropEffects.Copy;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }

        e.Handled = true;
    }

    protected override void OnDrop(DragEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnDrop(e);

        if (TryGetDroppedFile(e, out string? filePath) && FileDropCommand is { } command && command.CanExecute(filePath))
        {
            command.Execute(filePath);
            e.Handled = true;
        }
    }

    private static bool TryGetDroppedFile(DragEventArgs e, out string? filePath)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files && !string.IsNullOrWhiteSpace(files[0]))
        {
            filePath = files[0];
            return true;
        }

        filePath = null;
        return false;
    }
}
