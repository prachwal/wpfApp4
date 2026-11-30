using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>WAV recording of a machine's sound: start and stop, the save dialog, and the report of a file that cannot be written.</summary>
public abstract partial class MachineViewModelBase
{
    [ObservableProperty]
    public partial bool IsRecordingWav { get; set; }

    /// <summary>The session that records the sound; null for a machine without a recorder.</summary>
    protected virtual IWavRecordingSession? WavSession => null;

    /// <summary>Title, file name, initial folder and filter of the save dialog; null for a machine without a recorder.</summary>
    protected virtual (string Title, string FileName, string InitialDirectory, string Filter)? DescribeWavDialog() => null;

    /// <summary>Runs after a recording started.</summary>
    protected virtual void OnWavStarted(string filePath)
    {
    }

    /// <summary>Runs after a recording stopped. <paramref name="filePath"/> is the saved file, or null when nothing was saved.</summary>
    protected virtual void OnWavStopped(string? filePath)
    {
    }

    /// <summary>Runs when the file could not be opened. The recording did not start.</summary>
    protected virtual void OnWavFailed(Exception exception, string filePath)
    {
    }

    public virtual bool StartWavRecording(string filePath)
    {
        IWavRecordingSession? session = WavSession;
        if (string.IsNullOrWhiteSpace(filePath) || session is null)
        {
            return false;
        }

        try
        {
            session.StartWavRecording(filePath);
            IsRecordingWav = session.IsRecordingWav;
            OnWavStarted(filePath);
            return IsRecordingWav;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            IsRecordingWav = session.IsRecordingWav;
            OnWavFailed(ex, filePath);
            return false;
        }
    }

    public virtual string? StopWavRecording()
    {
        IWavRecordingSession? session = WavSession;
        if (session is null)
        {
            return null;
        }

        string? path = session.StopWavRecording();
        IsRecordingWav = session.IsRecordingWav;
        OnWavStopped(path);
        return path;
    }

    [RelayCommand]
    private void ToggleWavRecording()
    {
        if (IsRecordingWav)
        {
            _ = StopWavRecording();
            return;
        }

        var description = DescribeWavDialog();
        if (description is null)
        {
            return;
        }

        SaveFileDialog dialog = new()
        {
            Title = description.Value.Title,
            InitialDirectory = description.Value.InitialDirectory,
            FileName = description.Value.FileName,
            Filter = description.Value.Filter,
            DefaultExt = ".wav",
        };

        if (dialog.ShowDialog() == true)
        {
            _ = StartWavRecording(dialog.FileName);
        }
    }
}
