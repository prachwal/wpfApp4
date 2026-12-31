using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Emu.Abstractions.Media;
using WpfApp4.Emu.Machines.Commodore;
using WpfApp4.Modules.Media.Services;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

public sealed record MediaPropertyRow(string Key, string Value);

/// <summary>One choice of the partition selector: 0 = first FAT volume, 1-4 = an MBR entry.</summary>
public sealed record MediaPartitionChoice(int Number, string Label);

/// <summary>
/// Format-agnostic disk &amp; tape image viewer/editor driven by <see cref="MediaFormatRegistry"/>.
/// Supports browsing, BASIC/text detokenization, hex dump, sector map and tape timeline, partitions of hard disk images,
/// mounting a PRG in a C64, and D64 editing. The window and the MCP tool <c>media_browser</c> share these operations.
/// </summary>
public sealed partial class MediaViewModel : ViewModelBase, IMediaBrowserController
{
    private readonly MediaFormatRegistry _registry;
    private readonly ILocalizationService _localizationService;
    private readonly IProgramMountLocator _programMounts;
    private readonly IReadOnlyList<string> _supportedExtensions;
    private IMediaImage? _currentImage;
    private byte[]? _currentRawBytes;
    private string? _currentFilePath;
    private bool _isEditableD64;
    private int _currentPartition;

    public MediaViewModel(MediaFormatRegistry registry, ILocalizationService localizationService, IProgramMountLocator programMounts)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(localizationService);
        ArgumentNullException.ThrowIfNull(programMounts);

        _registry = registry;
        _localizationService = localizationService;
        _programMounts = programMounts;
        _supportedExtensions = [.. _registry.Formats.SelectMany(f => f.Extensions).Distinct(StringComparer.OrdinalIgnoreCase)];

        SupportedFormatsSummary = string.Join("  •  ", _registry.Formats.Select(f => $"{f.Name} ({string.Join('/', f.Extensions)})"));
        SectorInfoText = _localizationService.GetString("Media_SectorHint");
        _localizationService.LanguageChanged += OnLanguageChanged;
    }

    public ILocalizationService Loc => _localizationService;

    public override string Title => _localizationService.GetString("Media_Title");

    public string SupportedFormatsSummary { get; }

    public ObservableCollection<MediaEntry> Entries { get; } = [];

    public ObservableCollection<MediaPropertyRow> ImageProperties { get; } = [];

    public ObservableCollection<MediaPartitionChoice> Partitions { get; } = [];

    /// <summary>The open image for the sector map and the timeline; null when none is open.</summary>
    public IMediaImage? Image => _currentImage;

    public IReadOnlyList<TapeSegment> Segments => _currentImage?.Segments ?? [];

    public bool HasSegments => Segments.Count > 0;

    public bool HasPartitions => Partitions.Count > 0;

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
    public partial bool IsDisk { get; set; }

    [ObservableProperty]
    public partial bool IsTape { get; set; }

    /// <summary>Partition of a hard disk image: 0 = first FAT volume, 1-4 = MBR entry. Changing it reopens the image.</summary>
    [ObservableProperty]
    public partial int Partition { get; set; }

    [ObservableProperty]
    public partial string ImageTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ImageSubtitle { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExportSelectedEntryCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteSelectedEntryCommand))]
    [NotifyCanExecuteChangedFor(nameof(MountInC64Command))]
    [NotifyCanExecuteChangedFor(nameof(MountAndRunInC64Command))]
    public partial MediaEntry? SelectedEntry { get; set; }

    [ObservableProperty]
    public partial string PreviewTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string PreviewText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string HexDumpText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SectorsSummaryText { get; set; } = string.Empty;

    /// <summary>Sectors of the selected entry, marked on the sector map.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<(int Side, int Track, int Sector)> Highlight { get; set; } = [];

    /// <summary>The sector last picked on the map.</summary>
    [ObservableProperty]
    public partial (int Side, int Track, int Sector)? SelectedSector { get; set; }

    [ObservableProperty]
    public partial string SectorInfoText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SectorHexText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? StatusMessage { get; set; }

    /// <summary>Segment number of the selected entry on the tape timeline; -1 when none.</summary>
    public int SelectedSegmentIndex => SelectedEntry?.Index ?? -1;

    public bool LoadImageBytes(string fileName, byte[] data, int partition = 0)
    {
        ArgumentNullException.ThrowIfNull(data);
        try
        {
            IMediaImage image = _registry.Open(fileName, data, partition);
            _currentImage = image;
            _currentRawBytes = data;
            _currentFilePath = fileName;
            _currentPartition = partition;
            _isEditableD64 = string.Equals(image.FormatName, "D64", StringComparison.OrdinalIgnoreCase)
                && data.Length >= D64Image.StandardSize;

            HasImage = true;
            CanEditImage = image is IWritableMediaImage || _isEditableD64;
            IsDisk = image.Kind == MediaKind.Disk;
            IsTape = image.Kind == MediaKind.Tape;
            ImageTitle = string.IsNullOrWhiteSpace(image.Title) ? Path.GetFileName(fileName) : image.Title;
            ImageSubtitle = $"{image.FormatName} • {image.System} • {image.Kind}";

            RebuildPartitions(fileName, data);
            Partition = partition;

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

            ClearSector();
            SelectedEntry = Entries.Count > 0 ? Entries[0] : null;
            if (SelectedEntry is null)
            {
                ClearPreview();
            }

            OnPropertyChanged(nameof(Image));
            OnPropertyChanged(nameof(Segments));
            OnPropertyChanged(nameof(HasSegments));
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
        if (_currentImage is IWritableMediaImage writable)
        {
            try
            {
                if (!writable.WriteFile(prgName, prgData, "PRG"))
                    return false;
                return LoadImageBytes(_currentFilePath ?? "disk.img", writable.RawBytes);
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or InvalidDataException)
            {
                StatusMessage = ex.Message;
                return false;
            }
        }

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
        OnPropertyChanged(nameof(SelectedSegmentIndex));
        if (value is null || _currentImage is null)
        {
            ClearPreview();
            Highlight = [];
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
        Highlight = sectors;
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

    partial void OnPartitionChanged(int value)
    {
        if (value == _currentPartition || _currentRawBytes is null || _currentFilePath is null)
        {
            return;
        }

        if (!LoadImageBytes(_currentFilePath, _currentRawBytes, value))
        {
            Partition = _currentPartition;
        }
    }

    [RelayCommand]
    private void OpenImage()
    {
        OpenFileDialog dialog = new()
        {
            Title = _localizationService.GetString("Media_OpenDialogTitle"),
            InitialDirectory = SampleDirectoryLocator.Resolve("media") ?? string.Empty,
            Filter = _registry.FileFilter
        };

        if (FileDialogs.Show(dialog))
        {
            OpenFromPath(dialog.FileName);
        }
    }

    /// <summary>Files dropped on the window: the first one is opened.</summary>
    [RelayCommand]
    private void DropFiles(string[]? files)
    {
        if (files is { Length: > 0 })
        {
            OpenFromPath(files[0]);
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

        if (FileDialogs.Show(dialog))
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

        if (FileDialogs.Show(dialog))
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
        if (_currentImage is IWritableMediaImage writable && SelectedEntry is not null)
        {
            try
            {
                if (writable.DeleteFile(SelectedEntry.Name))
                    LoadImageBytes(_currentFilePath ?? "disk.img", writable.RawBytes);
                return;
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                StatusMessage = ex.Message;
                return;
            }
        }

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

        if (FileDialogs.Show(dialog))
        {
            File.WriteAllBytes(dialog.FileName, _currentRawBytes);
            _currentFilePath = dialog.FileName;
            StatusMessage = _localizationService.Format("Media_SavedStatusFormat", Path.GetFileName(dialog.FileName));
        }
    }

    /// <summary>Sector clicked on the map: shows its state, owner and hex dump, and selects the owning entry.</summary>
    [RelayCommand]
    private void SelectSectorFromMap((int Side, int Track, int Sector) location)
    {
        _ = SelectSector(location.Side, location.Track, location.Sector);
    }

    /// <summary>Segment clicked on the timeline: selects the entry with the same number.</summary>
    [RelayCommand]
    private void SelectSegmentFromTimeline(int index)
    {
        _ = SelectSegment(index);
    }

    [RelayCommand(CanExecute = nameof(CanMountProgram))]
    private void MountInC64() => _ = MountProgramCore(run: false);

    [RelayCommand(CanExecute = nameof(CanMountProgram))]
    private void MountAndRunInC64() => _ = MountProgramCore(run: true);

    private bool CanMountProgram() => _currentImage is not null && SelectedEntry is { Type: "PRG", Size: > 0 };

    private void ClearPreview()
    {
        PreviewTitle = string.Empty;
        PreviewText = string.Empty;
        HexDumpText = string.Empty;
        SectorsSummaryText = "—";
    }

    private void ClearSector()
    {
        SelectedSector = null;
        SectorHexText = string.Empty;
        SectorInfoText = _localizationService.GetString("Media_SectorHint");
    }

    private void RebuildPartitions(string fileName, byte[] data)
    {
        Partitions.Clear();
        if (_registry.Detect(fileName, data) is IMediaPartitionFormat partitioned)
        {
            IReadOnlyList<MediaPartitionInfo> partitions = partitioned.ReadPartitions(data);
            if (partitions.Count > 0)
            {
                Partitions.Add(new MediaPartitionChoice(0, _localizationService.GetString("Media_PartitionFirstFat")));
                foreach (MediaPartitionInfo partition in partitions)
                {
                    long megabytes = partition.Sectors * 512 / 1024 / 1024;
                    string label = _localizationService.Format("Media_PartitionFormat", partition.Number, partition.TypeName, megabytes, partition.StartLba);
                    if (!string.IsNullOrWhiteSpace(partition.Name))
                        label = $"{partition.Name}: {label}";
                    Partitions.Add(new MediaPartitionChoice(partition.Number, label));
                }
            }
        }

        OnPropertyChanged(nameof(HasPartitions));
    }

    private bool OpenFromPath(string path, int partition = 0)
    {
        try
        {
            return LoadImageBytes(path, File.ReadAllBytes(path), partition);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusMessage = ex.Message;
            return false;
        }
    }

    private bool MountProgramCore(bool run)
    {
        if (!CanMountProgram() || _currentImage is null || SelectedEntry is null)
        {
            StatusMessage = _localizationService.GetString("Media_SelectPrgFirst");
            return false;
        }

        ProgramMountTarget? target = _programMounts.Find();
        if (target is null)
        {
            StatusMessage = _localizationService.GetString("Media_NoProgramMachine");
            return false;
        }

        string machineName = target.Machine.GetStatus().MachineName;
        if (!target.Machine.IsPoweredOn)
        {
            StatusMessage = _localizationService.Format("Media_ProgramNeedsPowerFormat", machineName);
            return false;
        }

        // The PRG goes onto a made-up disk in memory: no host file is involved, so there is no medium lock to take.
        ReadOnlyMemory<byte> prg = _currentImage.ReadEntry(SelectedEntry);
        if (!target.Disk.InsertProgramDisk(SelectedEntry.Name, prg))
        {
            StatusMessage = target.Disk.ProgramDiskError ?? _localizationService.GetString("Media_ProgramMountFailed");
            return false;
        }

        if (run && !target.Machine.SendText("LOAD\"*\",8,1\nRUN\n"))
        {
            StatusMessage = _localizationService.GetString("Media_ProgramRunFailed");
            return false;
        }

        StatusMessage = _localizationService.Format(run ? "Media_RunningStatusFormat" : "Media_MountedStatusFormat", SelectedEntry.Name, machineName);
        return true;
    }

    private void OnLanguageChanged(object? sender, CultureInfo e) => OnPropertyChanged(nameof(Title));

    private static string SectorStateName(SectorState state) => state.ToString();

    private string LocalizedSectorState(SectorState state) => state switch
    {
        SectorState.Free => _localizationService.GetString("Media_SectorFree"),
        SectorState.Used => _localizationService.GetString("Media_SectorUsed"),
        SectorState.System => _localizationService.GetString("Media_SectorSystem"),
        SectorState.Bad => _localizationService.GetString("Media_SectorBad"),
        _ => _localizationService.GetString("Media_SectorUnknown"),
    };

    private void ShowSector(int side, int track, int sector)
    {
        if (_currentImage is null)
        {
            return;
        }

        SectorInfo info = _currentImage.GetSector(side, track, sector);
        ReadOnlyMemory<byte> data = _currentImage.ReadSector(side, track, sector);
        SelectedSector = (side, track, sector);
        SectorHexText = FormatHexDump(data.Span, maxBytes: 4096);
        SectorInfoText = _localizationService.Format("Media_SectorInfoFormat", side, track, sector, LocalizedSectorState(info.State))
            + OwnerText(info)
            + (info.Note is null ? string.Empty : $" ({info.Note})");

        if (OwnerOf(info) is { } owner && !ReferenceEquals(SelectedEntry, owner))
        {
            SelectedEntry = owner;
        }
    }

    private string OwnerText(SectorInfo info) =>
        OwnerOf(info) is { } owner ? _localizationService.Format("Media_SectorOwnerFormat", owner.Name) : string.Empty;

    private MediaEntry? OwnerOf(SectorInfo info) =>
        info.EntryIndex >= 0 ? Entries.FirstOrDefault(entry => entry.Index == info.EntryIndex) : null;

    // ---- IMediaBrowserController: the same operations for the MCP tool media_browser ----

    public MediaBrowserState GetState(int limit = 200)
    {
        MediaBrowserSector? sector = null;
        if (_currentImage is not null && SelectedSector is { } location)
        {
            SectorInfo info = _currentImage.GetSector(location.Side, location.Track, location.Sector);
            sector = new MediaBrowserSector(
                location.Side,
                location.Track,
                location.Sector,
                SectorStateName(info.State),
                OwnerOf(info)?.Name,
                info.Note,
                FormatHexDump(_currentImage.ReadSector(location.Side, location.Track, location.Sector).Span, maxBytes: 4096));
        }

        return new MediaBrowserState(
            IsOpen: _currentImage is not null,
            FileName: _currentFilePath is null ? null : Path.GetFileName(_currentFilePath),
            Format: _currentImage?.FormatName,
            System: _currentImage?.System,
            Kind: _currentImage?.Kind.ToString(),
            Status: StatusMessage ?? string.Empty,
            Partition: _currentPartition,
            Partitions: [.. Partitions.Select(choice => new MediaBrowserPartition(choice.Number, choice.Label))],
            EntryCount: Entries.Count,
            Entries: [.. Entries.Take(Math.Clamp(limit, 1, 5000))],
            SelectedEntryIndex: SelectedEntry?.Index ?? -1,
            SegmentCount: Segments.Count,
            Sector: sector,
            SupportedExtensions: _supportedExtensions);
    }

    public bool OpenFile(string path, int partition = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return OpenFromPath(path, partition);
    }

    public bool SelectPartition(int partition)
    {
        if (_currentRawBytes is null || _currentFilePath is null)
        {
            StatusMessage = _localizationService.GetString("Media_NoImageOpen");
            return false;
        }

        Partition = partition;
        return _currentPartition == partition;
    }

    public bool SelectEntry(int index)
    {
        if (Entries.FirstOrDefault(entry => entry.Index == index) is not { } entry)
        {
            StatusMessage = _localizationService.GetString("Media_NoSuchEntry");
            return false;
        }

        SelectedEntry = entry;
        return true;
    }

    public bool SelectSegment(int index)
    {
        if (!HasSegments || index < 0 || index >= Entries.Count)
        {
            StatusMessage = _localizationService.GetString("Media_NoSuchEntry");
            return false;
        }

        SelectedEntry = Entries[index];
        return true;
    }

    public bool SelectSector(int side, int track, int sector)
    {
        DiskGeometryInfo? geometry = _currentImage?.Geometry;
        if (_currentImage is null || geometry is null || !IsDisk)
        {
            StatusMessage = _localizationService.GetString("Media_NoImageOpen");
            return false;
        }

        bool inside = side >= 0 && side < geometry.Sides
            && track >= geometry.FirstTrack && track < geometry.FirstTrack + geometry.Tracks
            && sector >= 0 && sector < geometry.SectorsOnTrack(side, track);
        if (!inside)
        {
            StatusMessage = _localizationService.GetString("Media_SectorOutOfRange");
            return false;
        }

        ShowSector(side, track, sector);
        return true;
    }

    public bool ExtractSelected(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (_currentImage is null || SelectedEntry is null)
        {
            StatusMessage = _localizationService.GetString("Media_NoEntrySelected");
            return false;
        }

        try
        {
            ReadOnlyMemory<byte> raw = _currentImage.ReadEntry(SelectedEntry);
            File.WriteAllBytes(path, raw.ToArray());
            StatusMessage = _localizationService.Format("Media_ExportedStatusFormat", Path.GetFileName(path), raw.Length);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusMessage = ex.Message;
            return false;
        }
    }

    public bool MountProgram(bool run) => MountProgramCore(run);

    public MediaPreview? ReadSelectedPreview() =>
        _currentImage is not null && SelectedEntry is not null ? _currentImage.Preview(SelectedEntry) : null;

    public bool CreateImage(string path, string? volumeName = null, int blocks = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string ext = Path.GetExtension(path);
        ICreatableMediaFormat? format = _registry.Formats
            .OfType<ICreatableMediaFormat>()
            .FirstOrDefault(f => f.Extensions.Contains(ext, StringComparer.OrdinalIgnoreCase));
        if (format is null)
        {
            StatusMessage = $"Tworzenie obrazów nie jest obsługiwane dla rozszerzenia '{ext}'.";
            return false;
        }
        try
        {
            string fullPath = Path.GetFullPath(path);
            if (Path.GetDirectoryName(fullPath) is { } dir) Directory.CreateDirectory(dir);
            byte[] bytes = format.CreateImage(volumeName ?? "VOLUME", blocks);
            File.WriteAllBytes(fullPath, bytes);
            return OpenFromPath(fullPath, 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            StatusMessage = ex.Message;
            return false;
        }
    }

    public bool WriteFile(string name, byte[] data, string? fileType = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(data);
        if (_currentImage is not IWritableMediaImage writable || _currentFilePath is null)
        {
            StatusMessage = "Otwarty obraz nie obsługuje zapisu plików.";
            return false;
        }
        if (!writable.WriteFile(name, data, fileType))
        {
            StatusMessage = $"Nie udało się zapisać pliku '{name}' w obrazie.";
            return false;
        }
        File.WriteAllBytes(_currentFilePath, writable.RawBytes);
        return OpenFromPath(_currentFilePath, _currentPartition);
    }

    public bool DeleteFile(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (_currentImage is not IWritableMediaImage writable || _currentFilePath is null)
        {
            StatusMessage = "Otwarty obraz nie obsługuje usuwania plików.";
            return false;
        }
        if (!writable.DeleteFile(name))
        {
            StatusMessage = $"Nie znaleziono pliku '{name}' w obrazie.";
            return false;
        }
        File.WriteAllBytes(_currentFilePath, writable.RawBytes);
        return OpenFromPath(_currentFilePath, _currentPartition);
    }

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
