using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Emu.Abstractions.Media;
using WpfApp4.Emu.Machines.Commodore;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

public sealed record MediaPropertyRow(string Key, string Value);

/// <summary>
/// Format-agnostic disk &amp; tape image viewer/editor driven by <see cref="MediaFormatRegistry"/>.
/// Supports browsing, BASIC/text detokenization, hex dump, sector/tape maps, and D64 editing.
/// </summary>
public sealed partial class MediaViewModel : ViewModelBase
{
    private readonly MediaFormatRegistry _registry;
    private readonly ILocalizationService _localizationService;
    private IMediaImage? _currentImage;
    private byte[]? _currentRawBytes;
    private string? _currentFilePath;
    private bool _isEditableD64;

    public MediaViewModel(MediaFormatRegistry registry, ILocalizationService localizationService)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(localizationService);

        _registry = registry;
        _localizationService = localizationService;

        SupportedFormatsSummary = string.Join("  •  ", _registry.Formats.Select(f => $"{f.Name} ({string.Join('/', f.Extensions)})"));
        _localizationService.LanguageChanged += OnLanguageChanged;
    }

    public ILocalizationService Loc => _localizationService;

    public override string Title => _localizationService.GetString("Media_Title");

    public string SupportedFormatsSummary { get; }

    public ObservableCollection<MediaEntry> Entries { get; } = [];

    public ObservableCollection<MediaPropertyRow> ImageProperties { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ImportPrgCommand))]
    [NotifyCanExecuteChangedFor(nameof(SaveImageCommand))]
    public partial bool HasImage { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ImportPrgCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteSelectedEntryCommand))]
    [NotifyCanExecuteChangedFor(nameof(SaveImageCommand))]
    public partial bool CanEditImage { get; set; }

    [ObservableProperty]
    public partial string ImageTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ImageSubtitle { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExportSelectedEntryCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteSelectedEntryCommand))]
    public partial MediaEntry? SelectedEntry { get; set; }

    [ObservableProperty]
    public partial string PreviewTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string PreviewText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string HexDumpText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SectorsSummaryText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? StatusMessage { get; set; }

    public bool LoadImageBytes(string fileName, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        try
        {
            IMediaImage image = _registry.Open(fileName, data);
            _currentImage = image;
            _currentRawBytes = data;
            _currentFilePath = fileName;
            _isEditableD64 = string.Equals(image.FormatName, "D64", StringComparison.OrdinalIgnoreCase)
                && data.Length >= D64Image.StandardSize;

            HasImage = true;
            CanEditImage = _isEditableD64;
            ImageTitle = string.IsNullOrWhiteSpace(image.Title) ? Path.GetFileName(fileName) : image.Title;
            ImageSubtitle = $"{image.FormatName} • {image.System} • {image.Kind}";

            ImageProperties.Clear();
            foreach (KeyValuePair<string, string> prop in image.Properties)
            {
                ImageProperties.Add(new MediaPropertyRow(prop.Key, prop.Value));
            }

            Entries.Clear();
            foreach (MediaEntry entry in image.Entries)
            {
                Entries.Add(entry);
            }

            SelectedEntry = Entries.Count > 0 ? Entries[0] : null;
            if (SelectedEntry is null)
            {
                ClearPreview();
            }

            StatusMessage = _localizationService.Format("Media_LoadedStatusFormat", Path.GetFileName(fileName), Entries.Count);
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or ArgumentException)
        {
            StatusMessage = ex.Message;
            return false;
        }
    }

    public bool CreateBlankD64(string diskName = "NEW DISK")
    {
        D64Image d64 = D64Image.CreateBlank(35, diskName);
        byte[] bytes = d64.ToBytes();
        return LoadImageBytes($"{diskName.ToLowerInvariant().Replace(' ', '_')}.d64", bytes);
    }

    public bool ImportPrgToCurrentD64(string prgName, byte[] prgData)
    {
        if (!_isEditableD64 || _currentRawBytes is null)
        {
            return false;
        }

        try
        {
            D64Image d64 = new(_currentRawBytes);
            d64.WriteFile(prgName, prgData, D64Image.FileType.Prg);
            byte[] updated = d64.ToBytes();
            return LoadImageBytes(_currentFilePath ?? "disk.d64", updated);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or InvalidDataException)
        {
            StatusMessage = ex.Message;
            return false;
        }
    }

    partial void OnSelectedEntryChanged(MediaEntry? value)
    {
        if (value is null || _currentImage is null)
        {
            ClearPreview();
            return;
        }

        MediaPreview preview = _currentImage.Preview(value);
        PreviewTitle = string.IsNullOrWhiteSpace(preview.TextKind)
            ? preview.Title
            : $"{preview.Title} ({preview.TextKind})";
        PreviewText = string.IsNullOrEmpty(preview.Text)
            ? _localizationService.GetString("Media_BinaryPreviewPlaceholder")
            : preview.Text;
        HexDumpText = FormatHexDump(preview.Raw.Span, maxBytes: 4096);

        IReadOnlyList<(int Side, int Track, int Sector)> sectors = _currentImage.SectorsOf(value);
        if (sectors.Count > 0)
        {
            SectorsSummaryText = string.Join(", ", sectors.Take(48).Select(s => $"T{s.Track}:S{s.Sector}"))
                + (sectors.Count > 48 ? $" ... (+{sectors.Count - 48})" : string.Empty);
        }
        else if (_currentImage.Segments.Count > 0)
        {
            SectorsSummaryText = string.Create(CultureInfo.InvariantCulture, $"{_currentImage.Segments.Count} tape segments");
        }
        else
        {
            SectorsSummaryText = "—";
        }
    }

    [RelayCommand]
    private void OpenImage()
    {
        string allExts = string.Join(";", _registry.Formats.SelectMany(f => f.Extensions).Distinct(StringComparer.OrdinalIgnoreCase).Select(e => $"*{e}"));
        string perFormat = string.Join("|", _registry.Formats.Select(f => $"{f.Name} ({string.Join(", ", f.Extensions)})|{string.Join(";", f.Extensions.Select(e => $"*{e}"))}"));

        OpenFileDialog dialog = new()
        {
            Title = _localizationService.GetString("Media_OpenDialogTitle"),
            InitialDirectory = SampleDirectoryLocator.Resolve("media") ?? string.Empty,
            Filter = $"All supported images ({allExts})|{allExts}|{perFormat}|All files (*.*)|*.*"
        };

        if (dialog.ShowDialog() == true)
        {
            byte[] data = File.ReadAllBytes(dialog.FileName);
            LoadImageBytes(dialog.FileName, data);
        }
    }

    [RelayCommand]
    private void NewD64()
    {
        CreateBlankD64();
    }

    [RelayCommand(CanExecute = nameof(CanEditImage))]
    private void ImportPrg()
    {
        OpenFileDialog dialog = new()
        {
            Title = _localizationService.GetString("Media_ImportPrgTitle"),
            InitialDirectory = SampleDirectoryLocator.Resolve("c64") ?? string.Empty,
            Filter = "Commodore PRG (*.prg)|*.prg|All files (*.*)|*.*"
        };

        if (dialog.ShowDialog() == true)
        {
            string name = Path.GetFileNameWithoutExtension(dialog.FileName).ToUpperInvariant();
            if (name.Length > 16) name = name[..16];
            byte[] bytes = File.ReadAllBytes(dialog.FileName);
            ImportPrgToCurrentD64(name, bytes);
        }
    }

    [RelayCommand(CanExecute = nameof(CanExportEntry))]
    private void ExportSelectedEntry()
    {
        if (SelectedEntry is null || _currentImage is null)
        {
            return;
        }

        string safeName = string.Concat(SelectedEntry.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();
        if (string.IsNullOrWhiteSpace(safeName)) safeName = "export";

        SaveFileDialog dialog = new()
        {
            Title = _localizationService.GetString("Media_ExportEntryTitle"),
            FileName = $"{safeName}.{SelectedEntry.Type.ToLowerInvariant()}",
            Filter = "All files (*.*)|*.*"
        };

        if (dialog.ShowDialog() == true)
        {
            ReadOnlyMemory<byte> raw = _currentImage.ReadEntry(SelectedEntry);
            File.WriteAllBytes(dialog.FileName, raw.ToArray());
            StatusMessage = _localizationService.Format("Media_ExportedStatusFormat", Path.GetFileName(dialog.FileName), raw.Length);
        }
    }

    private bool CanExportEntry() => SelectedEntry is not null && _currentImage is not null;

    [RelayCommand(CanExecute = nameof(CanDeleteEntry))]
    private void DeleteSelectedEntry()
    {
        if (!_isEditableD64 || _currentRawBytes is null || SelectedEntry is null)
        {
            return;
        }

        try
        {
            D64Image d64 = new(_currentRawBytes);
            d64.DeleteFile(SelectedEntry.Name);
            LoadImageBytes(_currentFilePath ?? "disk.d64", d64.ToBytes());
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            StatusMessage = ex.Message;
        }
    }

    private bool CanDeleteEntry() => CanEditImage && SelectedEntry is not null;

    [RelayCommand(CanExecute = nameof(CanEditImage))]
    private void SaveImage()
    {
        if (_currentRawBytes is null)
        {
            return;
        }

        SaveFileDialog dialog = new()
        {
            Title = _localizationService.GetString("Media_SaveDialogTitle"),
            InitialDirectory = SampleDirectoryLocator.Resolve("media") ?? string.Empty,
            FileName = Path.GetFileName(_currentFilePath ?? "disk.d64"),
            Filter = "Commodore D64 (*.d64)|*.d64|All files (*.*)|*.*"
        };

        if (dialog.ShowDialog() == true)
        {
            File.WriteAllBytes(dialog.FileName, _currentRawBytes);
            _currentFilePath = dialog.FileName;
            StatusMessage = _localizationService.Format("Media_SavedStatusFormat", Path.GetFileName(dialog.FileName));
        }
    }

    private void ClearPreview()
    {
        PreviewTitle = string.Empty;
        PreviewText = string.Empty;
        HexDumpText = string.Empty;
        SectorsSummaryText = "—";
    }

    private void OnLanguageChanged(object? sender, CultureInfo e) => OnPropertyChanged(nameof(Title));

    internal static string FormatHexDump(ReadOnlySpan<byte> data, int maxBytes = 4096)
    {
        if (data.IsEmpty)
        {
            return string.Empty;
        }

        int len = Math.Min(data.Length, maxBytes);
        StringBuilder sb = new(len * 4);
        for (int offset = 0; offset < len; offset += 16)
        {
            sb.Append(CultureInfo.InvariantCulture, $"{offset:X4}  ");
            int lineLen = Math.Min(16, len - offset);
            for (int i = 0; i < 16; i++)
            {
                if (i < lineLen)
                {
                    sb.Append(CultureInfo.InvariantCulture, $"{data[offset + i]:X2} ");
                }
                else
                {
                    sb.Append("   ");
                }

                if (i == 7) sb.Append(' ');
            }

            sb.Append(" |");
            for (int i = 0; i < lineLen; i++)
            {
                byte b = data[offset + i];
                sb.Append(b is >= 0x20 and <= 0x7E ? (char)b : '.');
            }

            sb.AppendLine("|");
        }

        if (data.Length > maxBytes)
        {
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"... ({data.Length - maxBytes} more bytes)"));
        }

        return sb.ToString();
    }
}
