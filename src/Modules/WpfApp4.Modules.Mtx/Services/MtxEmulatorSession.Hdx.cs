using System.IO;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Services;

namespace WpfApp4.Modules.Mtx.Services;

public sealed partial class MtxEmulatorSession
{
    private const string HardDiskSlot = "hdx";
    private const int HdxBlockSize = 256;
    private const int HdxMaxImageBytes = (1 << 21) * HdxBlockSize; // SASI's six-byte command addresses 21-bit LBAs.
    private byte[]? _hdxImage;
    private string? _hdxPath;
    private bool _hdxWritable;
    private MediaFileVersion? _hdxVersion;
    private byte[]? _hdxOriginalHash;

    public EmulatorHardDisk? HardDisk
    {
        get { lock (_sync) return _fdxAttached ? new(Path.GetFileName(_hdxPath), _hdxWritable, _hdxImage is not null, null) : null; }
    }

    public bool InsertHardDisk(string filePath, bool writable)
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (!_fdxAttached)
            {
                LastError = _localization.GetString("Mtx_HdxRequiresFdx");
                return false;
            }

            try
            {
                string path = Path.GetFullPath(filePath);
                FileInfo info = new(path);
                bool effectiveWritable = writable && !info.IsReadOnly;
                MediaLocks.Claim(this, HardDiskSlot, path, effectiveWritable);
                SaveHardDisk();
                using FileStream source = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                long length = source.Length;
                if (length is 0 or > HdxMaxImageBytes || length % HdxBlockSize != 0)
                {
                    LastError = _localization.GetString("Mtx_HdxInvalidImage");
                    return false;
                }

                byte[] image = new byte[(int)length];
                source.ReadExactly(image);
                MediaFileVersion? version = effectiveWritable ? MediaFileVersion.Of(path) : null;
                byte[]? hash = effectiveWritable ? SHA256.HashData(image) : null;
                _machine.Bus.SetHdxImage(image, effectiveWritable);
                _hdxImage = image;
                _hdxPath = path;
                _hdxWritable = effectiveWritable;
                _hdxVersion = version;
                _hdxOriginalHash = hash;
                LastError = null;
                return true;
            }
            catch (MediaInUseException) { LastError = MediaInUseException.MessageKey; return false; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            { LastError = ex.Message; return false; }
        }
    }

    public bool EjectHardDisk()
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            try
            {
                SaveHardDisk();
                if (_hdxImage is not null) _machine.Bus.SetHdxImage(null);
                _hdxImage = null;
                _hdxPath = null;
                _hdxWritable = false;
                _hdxVersion = null;
                _hdxOriginalHash = null;
                LastError = null;
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { LastError = ex.Message; return false; }
        }
    }

    private void SaveHardDisk(MediaFileVersion? recoveryVersion = null)
    {
        if (_hdxImage is null || _hdxPath is null || _hdxVersion is null) return;
        byte[] hash = SHA256.HashData(_hdxImage);
        if (hash.AsSpan().SequenceEqual(_hdxOriginalHash)) return;
        MediaFileVersion version = recoveryVersion ?? _hdxVersion;
        string temporary = _hdxPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        string target;
        try
        {
            File.WriteAllBytes(temporary, _hdxImage);
            target = version.PathToWrite(_hdxPath);
            File.Move(temporary, target, overwrite: string.Equals(target, _hdxPath, StringComparison.Ordinal));
        }
        finally { File.Delete(temporary); }
        version.Wrote(_hdxPath, target);
        _hdxVersion = version;
        _hdxPath = target;
        _hdxOriginalHash = hash;
    }

    private void SaveHardDiskOrBeside()
    {
        try { SaveHardDisk(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try { SaveHardDisk(MediaFileVersion.Unseen()); }
            catch (Exception fallback) when (fallback is IOException or UnauthorizedAccessException)
            { LogHdxWriteFailed(fallback, _hdxPath); }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not save HDX image {Path} or write its changes to a conflict file.")]
    private partial void LogHdxWriteFailed(Exception exception, string? path);
}
