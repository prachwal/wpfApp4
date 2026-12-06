using System.Globalization;
using System.Runtime.InteropServices;

namespace WpfApp4.Services;

/// <summary>
/// Low-latency quad-buffered WinMM PCM streaming recorder (44.1 kHz, 16-bit mono, zero external NuGet dependencies)
/// bound to the audio input device configured in Settings.
/// </summary>
public sealed class WinMmPcmRecorder : IDisposable
{
    public const uint WaveMapper = unchecked((uint)-1);
    private const ushort WaveFormatPcm = 1;
    private const uint WhdrDone = 0x00000001;
    private const int BufferCount = 4;
    private const int BufferDurationMs = 20;

    private readonly Action<ReadOnlySpan<short>> _writeSamples;
    private readonly int _sampleRate;
    private readonly string _threadName;
    private readonly object _stateLock = new();
    private CancellationTokenSource? _cts;
    private Thread? _audioThread;
    private string _deviceId = IAudioDeviceService.DefaultDeviceId;
    private volatile bool _paused;
    private volatile bool _reopenRequested;
    private bool _disposed;

    public WinMmPcmRecorder(Action<ReadOnlySpan<short>> writeSamples, int sampleRate = 44_100, string threadName = "Emulator-AudioIn")
    {
        ArgumentNullException.ThrowIfNull(writeSamples);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);

        _writeSamples = writeSamples;
        _sampleRate = sampleRate;
        _threadName = threadName;
    }

    public bool IsRunning => _audioThread is not null;

    public void UpdateDevice(string? deviceId)
    {
        string normalizedDevice = string.IsNullOrWhiteSpace(deviceId)
            ? IAudioDeviceService.DefaultDeviceId
            : deviceId;

        lock (_stateLock)
        {
            if (!string.Equals(_deviceId, normalizedDevice, StringComparison.OrdinalIgnoreCase))
            {
                _deviceId = normalizedDevice;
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
                Name = _threadName,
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

    public static uint ResolveDeviceId(string? deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId)
            || string.Equals(deviceId, IAudioDeviceService.DefaultDeviceId, StringComparison.OrdinalIgnoreCase))
        {
            return WaveMapper;
        }

        if (deviceId.StartsWith("winmm-in:", StringComparison.OrdinalIgnoreCase)
            && uint.TryParse(deviceId.AsSpan(9), CultureInfo.InvariantCulture, out uint parsed))
        {
            return parsed;
        }

        return WaveMapper;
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

            IntPtr hWaveIn = IntPtr.Zero;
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

                uint openResult = NativeMethods.waveInOpen(
                    out hWaveIn,
                    targetDeviceId,
                    ref format,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    0);

                if (openResult != 0 && targetDeviceId != WaveMapper)
                {
                    openResult = NativeMethods.waveInOpen(
                        out hWaveIn,
                        WaveMapper,
                        ref format,
                        IntPtr.Zero,
                        IntPtr.Zero,
                        0);
                }

                if (openResult != 0)
                {
                    return;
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
                    _ = NativeMethods.waveInPrepareHeader(hWaveIn, headerPtrs[i], (uint)headerSize);
                    _ = NativeMethods.waveInAddBuffer(hWaveIn, headerPtrs[i], (uint)headerSize);
                }

                if (NativeMethods.waveInStart(hWaveIn) != 0)
                {
                    return;
                }

                while (!ct.IsCancellationRequested && !_reopenRequested)
                {
                    bool handledAny = false;
                    for (int i = 0; i < BufferCount; i++)
                    {
                        NativeMethods.WaveHdr hdr = Marshal.PtrToStructure<NativeMethods.WaveHdr>(headerPtrs[i]);
                        if ((hdr.Flags & WhdrDone) != 0)
                        {
                            int recordedSamples = (int)Math.Min(hdr.BytesRecorded / sizeof(short), (uint)samplesPerBuffer);
                            if (!_paused && recordedSamples > 0)
                            {
                                _writeSamples(buffers[i].AsSpan(0, recordedSamples));
                            }

                            _ = NativeMethods.waveInAddBuffer(hWaveIn, headerPtrs[i], (uint)headerSize);
                            handledAny = true;
                        }
                    }

                    if (!handledAny)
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
                if (hWaveIn != IntPtr.Zero)
                {
                    _ = NativeMethods.waveInStop(hWaveIn);
                    _ = NativeMethods.waveInReset(hWaveIn);
                    for (int i = 0; i < BufferCount; i++)
                    {
                        if (headerPtrs[i] != IntPtr.Zero)
                        {
                            _ = NativeMethods.waveInUnprepareHeader(hWaveIn, headerPtrs[i], (uint)headerSize);
                        }
                    }

                    _ = NativeMethods.waveInClose(hWaveIn);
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

        [DllImport("winmm.dll", EntryPoint = "waveInOpen")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern uint waveInOpen(
            out IntPtr hWaveIn,
            uint uDeviceID,
            ref WaveFormatEx lpFormat,
            IntPtr dwCallback,
            IntPtr dwInstance,
            uint fdwOpen);

        [DllImport("winmm.dll", EntryPoint = "waveInPrepareHeader")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern uint waveInPrepareHeader(IntPtr hWaveIn, IntPtr lpWaveInHdr, uint uSize);

        [DllImport("winmm.dll", EntryPoint = "waveInAddBuffer")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern uint waveInAddBuffer(IntPtr hWaveIn, IntPtr lpWaveInHdr, uint uSize);

        [DllImport("winmm.dll", EntryPoint = "waveInStart")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern uint waveInStart(IntPtr hWaveIn);

        [DllImport("winmm.dll", EntryPoint = "waveInStop")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern uint waveInStop(IntPtr hWaveIn);

        [DllImport("winmm.dll", EntryPoint = "waveInReset")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern uint waveInReset(IntPtr hWaveIn);

        [DllImport("winmm.dll", EntryPoint = "waveInUnprepareHeader")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern uint waveInUnprepareHeader(IntPtr hWaveIn, IntPtr lpWaveInHdr, uint uSize);

        [DllImport("winmm.dll", EntryPoint = "waveInClose")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern uint waveInClose(IntPtr hWaveIn);
    }
}
