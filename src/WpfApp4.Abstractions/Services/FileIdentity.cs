using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace WpfApp4.Services;

/// <summary>
/// Which file or folder a path leads to. Hard links, symbolic links and junctions to one file give the same answer, as
/// do two shares of one NTFS volume where the server reports file ids.
/// </summary>
internal static partial class FileIdentity
{
    private const uint ShareAll = 0x7;
    private const uint OpenExisting = 3;
    private const uint BackupSemantics = 0x02000000; // needed to open a folder
    private const int FileIdInfoClass = 18;

    /// <summary>The id Windows gives the file; the full path when it does not exist or its file system has no ids.</summary>
    public static string Of(string path)
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        using SafeFileHandle handle = CreateFile(full, 0, ShareAll, IntPtr.Zero, OpenExisting, BackupSemantics, IntPtr.Zero);
        if (!handle.IsInvalid
            && GetFileInformationByHandleEx(handle, FileIdInfoClass, out FileIdInfo info, (uint)Marshal.SizeOf<FileIdInfo>())
            && (info.IdLow != 0 || info.IdHigh != 0))
        {
            return $"id:{info.VolumeSerialNumber:X}:{info.IdHigh:X}:{info.IdLow:X}";
        }

        return "path:" + full.ToUpperInvariant();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileIdInfo
    {
        public ulong VolumeSerialNumber;
        public ulong IdLow;
        public ulong IdHigh;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(
        string fileName, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int infoClass, out FileIdInfo info, uint size);
}
