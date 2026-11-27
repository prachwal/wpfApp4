using System.Globalization;
using System.Runtime.InteropServices;
using WpfApp4.Services;

namespace WpfApp4.Modules.Emulator.Services;

/// <summary>
/// Low-latency quad-buffered WinMM PCM streaming player (44.1 kHz, 16-bit mono, zero external NuGet dependencies)
/// bound to the audio output device, master volume, and mute flag configured in Settings.
/// </summary>
public sealed class WinMmAudioStreamPlayer : IDisposable
{
    internal const uint WaveMapper = unchecked((uint)-1);
    private const ushort WaveFormatPcm = 1;
    private const uint WhdrDone = 0x00000001;
    private const int BufferCount = 4;
    private const int BufferDurationMs = 20;

    private readonly Func<Span<short>, int> _readSamples;
    private readonly int _sampleRate;
    private readonly object _stateLock = new();
    private CancellationTokenSource? _cts;
    private Thread? _audioThread;
    private string _deviceId = IAudioDeviceService.DefaultDeviceId;
    private int _volumePercent = 80;
    private bool _muted;
    private volatile bool _paused;
    private volatile bool _reopenRequested;
    private bool _disposed;

    public WinMmAudioStreamPlayer(Func<Span<short>, int> readSamples, int sampleRate = 44_100)
    {
        ArgumentNullException.ThrowIfNull(readSamples);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);

        _readSamples = readSamples;
        _sampleRate = sampleRate;
    }

    public bool IsRunning => _audioThread is not null;

    public void UpdateSettings(string? deviceId, int volumePercent, bool muted)
    {
        string normalizedDevice = string.IsNullOrWhiteSpace(deviceId)
            ? IAudioDeviceService.DefaultDeviceId
            : deviceId;
        int clampedVolume = Math.Clamp(volumePercent, 0, 100);

        lock (_stateLock)
        {
            bool deviceChanged = !string.Equals(_deviceId, normalizedDevice, StringComparison.OrdinalIgnoreCase);
            _deviceId = normalizedDevice;
            _volumePercent = clampedVolume;
            _muted = muted;
            if (deviceChanged)
            {
                _reopenRequested = true;
            }
        }
    }

    public void SetPaused(bool paused) => _paused = paused;

    public void Start()
    {
        lock (_stateLock)
        {
            if (_disposed || _audioThread is not null)
            {
                return;
            }

            CancellationTokenSource cts = new();
            _cts = cts;
            CancellationToken ct = cts.Token;

            Thread thread = new(() => RunAudioLoop(ct))
            {
                Name = "C64-SidAudio",
                IsBackground = true,
                Priority = ThreadPriority.AboveNormal
            };
            _audioThread = thread;
            thread.Start();
        }
    }

    public void Stop()
    {
        CancellationTokenSource? cts;
        Thread? thread;
        lock (_stateLock)
        {
            cts = _cts;
            thread = _audioThread;
            _cts = null;
            _audioThread = null;
        }

        if (cts is not null)
        {
            cts.Cancel();
            if (thread is not null && thread.IsAlive && thread != Thread.CurrentThread)
            {
                thread.Join(millisecondsTimeout: 500);
            }

            cts.Dispose();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Stop();
    }

    internal static uint ResolveDeviceId(string? deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId)
            || string.Equals(deviceId, IAudioDeviceService.DefaultDeviceId, StringComparison.OrdinalIgnoreCase))
        {
            return WaveMapper;
        }

        if (deviceId.StartsWith("winmm:", StringComparison.OrdinalIgnoreCase)
            && uint.TryParse(deviceId.AsSpan(6), CultureInfo.InvariantCulture, out uint parsed))
        {
            return parsed;
        }

        return WaveMapper;
    }

    internal static void ApplyVolume(Span<short> buffer, int volumePercent, bool muted)
    {
        if (muted || volumePercent <= 0)
        {
            buffer.Clear();
            return;
        }

        if (volumePercent >= 100)
        {
            return;
        }

        int scaleFixed = (volumePercent * 32768) / 100;
        for (int i = 0; i < buffer.Length; i++)
        {
            buffer[i] = (short)((buffer[i] * scaleFixed) >> 15);
        }
    }

    private void RunAudioLoop(CancellationToken ct)
    {
        int samplesPerBuffer = Math.Max(256, _sampleRate * BufferDurationMs / 1000);
        int byteLength = samplesPerBuffer * sizeof(short);

        while (!ct.IsCancellationRequested)
        {
            uint targetDeviceId;
            lock (_stateLock)
            {
                targetDeviceId = ResolveDeviceId(_deviceId);
                _reopenRequested = false;
            }

            IntPtr hWaveOut = IntPtr.Zero;
            short[][] buffers = new short[BufferCount][];
            GCHandle[] pinnedBuffers = new GCHandle[BufferCount];
            IntPtr[] headerPtrs = new IntPtr[BufferCount];
            int headerSize = Marshal.SizeOf<NativeMethods.WaveHdr>();

            try
            {
                NativeMethods.WaveFormatEx format = new()
                {
                    FormatTag = WaveFormatPcm,
                    Channels = 1,
                    SamplesPerSec = (uint)_sampleRate,
                    AvgBytesPerSec = (uint)(_sampleRate * sizeof(short)),
                    BlockAlign = sizeof(short),
                    BitsPerSample = 16,
                    Size = 0
                };

                uint openResult = NativeMethods.waveOutOpen(
                    out hWaveOut,
                    targetDeviceId,
                    ref format,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    0);

                if (openResult != 0 && targetDeviceId != WaveMapper)
                {
                    // Fallback to system default Wave Mapper if configured device is no longer attached
                    openResult = NativeMethods.waveOutOpen(
                        out hWaveOut,
                        WaveMapper,
                        ref format,
                        IntPtr.Zero,
                        IntPtr.Zero,
                        0);
                }

                if (openResult != 0)
                {
                    Thread.Sleep(250);
                    continue;
                }

                for (int i = 0; i < BufferCount; i++)
                {
                    buffers[i] = new short[samplesPerBuffer];
                    pinnedBuffers[i] = GCHandle.Alloc(buffers[i], GCHandleType.Pinned);
                    headerPtrs[i] = Marshal.AllocHGlobal(headerSize);
                    NativeMethods.WaveHdr hdr = new()
                    {
                        Data = pinnedBuffers[i].AddrOfPinnedObject(),
                        BufferLength = (uint)byteLength,
                        Flags = 0
                    };
                    Marshal.StructureToPtr(hdr, headerPtrs[i], false);
                    _ = NativeMethods.waveOutPrepareHeader(hWaveOut, headerPtrs[i], (uint)headerSize);
                    FillBuffer(buffers[i]);
                    _ = NativeMethods.waveOutWrite(hWaveOut, headerPtrs[i], (uint)headerSize);
                }

                while (!ct.IsCancellationRequested && !_reopenRequested)
                {
                    bool submittedAny = false;
                    for (int i = 0; i < BufferCount; i++)
                    {
                        NativeMethods.WaveHdr hdr = Marshal.PtrToStructure<NativeMethods.WaveHdr>(headerPtrs[i]);
                        if ((hdr.Flags & WhdrDone) != 0)
                        {
                            FillBuffer(buffers[i]);
                            _ = NativeMethods.waveOutWrite(hWaveOut, headerPtrs[i], (uint)headerSize);
                            submittedAny = true;
                        }
                    }

                    if (!submittedAny)
                    {
                        Thread.Sleep(4);
                    }
                }
            }
            catch (DllNotFoundException)
            {
                return;
            }
            finally
            {
                if (hWaveOut != IntPtr.Zero)
                {
                    _ = NativeMethods.waveOutReset(hWaveOut);
                    for (int i = 0; i < BufferCount; i++)
                    {
                        if (headerPtrs[i] != IntPtr.Zero)
                        {
                            _ = NativeMethods.waveOutUnprepareHeader(hWaveOut, headerPtrs[i], (uint)headerSize);
                        }
                    }

                    _ = NativeMethods.waveOutClose(hWaveOut);
                }

                for (int i = 0; i < BufferCount; i++)
                {
                    if (headerPtrs[i] != IntPtr.Zero)
                    {
                        Marshal.FreeHGlobal(headerPtrs[i]);
                    }

                    if (pinnedBuffers[i].IsAllocated)
                    {
                        pinnedBuffers[i].Free();
                    }
                }
            }
        }
    }

    private void FillBuffer(short[] buffer)
    {
        if (_paused)
        {
            Array.Clear(buffer);
            return;
        }

        int vol;
        bool muted;
        lock (_stateLock)
        {
            vol = _volumePercent;
            muted = _muted;
        }

        _ = _readSamples(buffer);
        ApplyVolume(buffer, vol, muted);
    }

    private static class NativeMethods
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct WaveFormatEx
        {
            public ushort FormatTag;
            public ushort Channels;
            public uint SamplesPerSec;
            public uint AvgBytesPerSec;
            public ushort BlockAlign;
            public ushort BitsPerSample;
            public ushort Size;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct WaveHdr
        {
            public IntPtr Data;
            public uint BufferLength;
            public uint BytesRecorded;
            public IntPtr User;
            public uint Flags;
            public uint Loops;
            public IntPtr Next;
            public IntPtr Reserved;
        }

        [DllImport("winmm.dll", EntryPoint = "waveOutOpen")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern uint waveOutOpen(
            out IntPtr hWaveOut,
            uint uDeviceID,
            ref WaveFormatEx lpFormat,
            IntPtr dwCallback,
            IntPtr dwInstance,
            uint fdwOpen);

        [DllImport("winmm.dll", EntryPoint = "waveOutPrepareHeader")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern uint waveOutPrepareHeader(IntPtr hWaveOut, IntPtr lpWaveOutHdr, uint uSize);

        [DllImport("winmm.dll", EntryPoint = "waveOutWrite")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern uint waveOutWrite(IntPtr hWaveOut, IntPtr lpWaveOutHdr, uint uSize);

        [DllImport("winmm.dll", EntryPoint = "waveOutUnprepareHeader")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern uint waveOutUnprepareHeader(IntPtr hWaveOut, IntPtr lpWaveOutHdr, uint uSize);

        [DllImport("winmm.dll", EntryPoint = "waveOutReset")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern uint waveOutReset(IntPtr hWaveOut);

        [DllImport("winmm.dll", EntryPoint = "waveOutClose")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern uint waveOutClose(IntPtr hWaveOut);
    }
}
