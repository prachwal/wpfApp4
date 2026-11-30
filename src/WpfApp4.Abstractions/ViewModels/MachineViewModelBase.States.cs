using WpfApp4.Services;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace WpfApp4.ViewModels;

/// <summary>The operations of the save state flow.</summary>
public enum StateOperation
{
    QuickSave,
    QuickLoad,
    SaveFile,
    LoadFile,
}

/// <summary>
/// Save states: the quick slot kept in memory, and saving and loading a file, with their dialogs. A machine says what
/// it captures and restores and how it reports a failure; a failed operation leaves the quick slot and
/// <see cref="HasQuickSave"/> as they were.
/// </summary>
public abstract partial class MachineViewModelBase
{
    private object? _quickState;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(QuickLoadCommand))]
    public partial bool HasQuickSave { get; set; }

    /// <summary>True while a quick save is kept in memory.</summary>
    protected bool HasQuickState => _quickState is not null;

    /// <summary>
    /// Whether the operation may run now; runs first in each operation and may set a refusal reason. The default checks
    /// the power, the file name and the quick slot. A machine that adds checks keeps the order of its own old code.
    /// </summary>
    protected virtual bool CanUseState(StateOperation operation, string? filePath) =>
        IsPoweredOn && (operation switch
        {
            StateOperation.QuickLoad => HasQuickState,
            StateOperation.SaveFile => !string.IsNullOrWhiteSpace(filePath),
            StateOperation.LoadFile => !string.IsNullOrWhiteSpace(filePath) && File.Exists(filePath),
            _ => true,
        });

    /// <summary>Takes the state for the quick slot. Its failures go through <see cref="TryReportStateFailure"/>.</summary>
    protected abstract object CaptureQuickState();

    /// <summary>Puts a state from the quick slot back into the machine.</summary>
    protected abstract void RestoreQuickState(object state);

    /// <summary>The bytes of a state file. Runs after <see cref="CanUseState"/>.</summary>
    protected abstract byte[] SerializeState(string filePath);

    /// <summary>Puts the bytes of a state file back into the machine.</summary>
    protected abstract void RestoreStateBytes(string filePath, byte[] data);

    /// <summary>True when a save creates the folder of the file first. A machine that never did so keeps it that way.</summary>
    protected virtual bool CreatesStateFolder => false;

    /// <summary>Runs after any restore, quick or from a file, once the machine has the state.</summary>
    protected virtual void AfterStateRestored()
    {
    }

    /// <summary>Runs after an operation worked: the status text. The quick slot and the flag are already set.</summary>
    protected abstract void OnStateSucceeded(StateOperation operation, string filePath);

    /// <summary>
    /// Shows an exception that the old code of this machine caught for this operation, and returns true. Returns false
    /// for any other exception, which then propagates.
    /// </summary>
    protected virtual bool TryReportStateFailure(StateOperation operation, Exception exception, string filePath) => false;

    /// <summary>Title, file name, initial folder, filter and default extension of the dialog; null when there is none.</summary>
    protected virtual (string Title, string FileName, string InitialDirectory, string Filter, string DefaultExt)? DescribeStateDialog(bool saving) => null;

    /// <summary>Takes a quick save. A refused or failed save leaves the quick slot as it was.</summary>
    public bool QuickSaveState()
    {
        if (!CanUseState(StateOperation.QuickSave, null))
        {
            return false;
        }

        object state;
        try
        {
            state = CaptureQuickState();
        }
        catch (Exception exception)
        {
            if (!TryReportStateFailure(StateOperation.QuickSave, exception, string.Empty))
            {
                throw;
            }

            return false;
        }

        _quickState = state;
        HasQuickSave = true;
        OnStateSucceeded(StateOperation.QuickSave, string.Empty);
        return true;
    }

    /// <summary>Puts the quick save back. Without a quick save it returns false.</summary>
    public bool QuickLoadState()
    {
        object? state = _quickState;
        if (!CanUseState(StateOperation.QuickLoad, null) || state is null)
        {
            return false;
        }

        try
        {
            RestoreQuickState(state);
            AfterStateRestored();
            OnStateSucceeded(StateOperation.QuickLoad, string.Empty);
            return true;
        }
        catch (Exception exception)
        {
            if (!TryReportStateFailure(StateOperation.QuickLoad, exception, string.Empty))
            {
                throw;
            }

            return false;
        }
    }

    public bool SaveStateToFile(string filePath)
    {
        if (!CanUseState(StateOperation.SaveFile, filePath))
        {
            return false;
        }

        try
        {
            byte[] bytes = SerializeState(filePath);
            if (CreatesStateFolder)
            {
                string? dir = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(dir))
                {
                    _ = Directory.CreateDirectory(dir);
                }
            }

            File.WriteAllBytes(filePath, bytes);
            OnStateSucceeded(StateOperation.SaveFile, filePath);
            return true;
        }
        catch (Exception exception)
        {
            if (!TryReportStateFailure(StateOperation.SaveFile, exception, filePath))
            {
                throw;
            }

            return false;
        }
    }

    public bool LoadStateFromFile(string filePath)
    {
        if (!CanUseState(StateOperation.LoadFile, filePath))
        {
            return false;
        }

        try
        {
            byte[] data = File.ReadAllBytes(filePath);
            RestoreStateBytes(filePath, data);
            AfterStateRestored();
            OnStateSucceeded(StateOperation.LoadFile, filePath);
            return true;
        }
        catch (Exception exception)
        {
            if (!TryReportStateFailure(StateOperation.LoadFile, exception, filePath))
            {
                throw;
            }

            return false;
        }
    }

    [RelayCommand]
    private void QuickSave() => _ = QuickSaveState();

    [RelayCommand(CanExecute = nameof(HasQuickSave))]
    private void QuickLoad() => _ = QuickLoadState();

    [RelayCommand]
    private void SaveStateFile()
    {
        var description = DescribeStateDialog(saving: true);
        if (description is null)
        {
            return;
        }

        SaveFileDialog dialog = new()
        {
            Title = description.Value.Title,
            InitialDirectory = description.Value.InitialDirectory,
            FileName = description.Value.FileName,
            DefaultExt = description.Value.DefaultExt,
            Filter = description.Value.Filter,
        };

        if (FileDialogs.Show(dialog))
        {
            _ = SaveStateToFile(dialog.FileName);
        }
    }

    [RelayCommand]
    private void LoadStateFile()
    {
        var description = DescribeStateDialog(saving: false);
        if (description is null)
        {
            return;
        }

        OpenFileDialog dialog = new()
        {
            Title = description.Value.Title,
            InitialDirectory = description.Value.InitialDirectory,
            FileName = description.Value.FileName,
            DefaultExt = description.Value.DefaultExt,
            Filter = description.Value.Filter,
        };

        if (FileDialogs.Show(dialog))
        {
            _ = LoadStateFromFile(dialog.FileName);
        }
    }
}
