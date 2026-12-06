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
    private readonly string _threadName;
    private readonly object _stateLock = new();
    private CancellationTokenSource? _cts;
    private Thread? _audioThread;
    private string _deviceId = IAudioDeviceService.DefaultDeviceId;
    private AudioInputChannelMode _channelMode = AudioInputChannelMode.MonoMix;
    private int _gainPercent = 100;
    private int _sampleRate;
    private int _bitsPerSample = 16;
    private volatile bool _paused;
    private volatile bool _reopenRequested;
    private bool _disposed;

    public WinMmPcmRecorder(Action<ReadOnlySpan<short>> writeSamples, int sampleRate = 44_100, string threadName = "Emulator-AudioIn")
    {
        ArgumentNullException.ThrowIfNull(writeSamples);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);

        _writeSamples = writeSamples;
        _sampleRate = Math.Clamp(sampleRate, 11_025, 48_000);
        _threadName = threadName;
    }

    public bool IsRunning => _audioThread is not null;

    public void UpdateDevice(string? deviceId) => UpdateSettings(deviceId);

    public void UpdateSettings(
        string? deviceId,
        AudioInputChannelMode channelMode = AudioInputChannelMode.MonoMix,
        int gainPercent = 100,
        int sampleRate = 44_100,
        int bitsPerSample = 16)
    {
        string normalizedDevice = string.IsNullOrWhiteSpace(deviceId)
            ? IAudioDeviceService.DefaultDeviceId
            : deviceId;
        int clampedGain = Math.Clamp(gainPercent, 0, 200);
        int clampedSampleRate = Math.Clamp(sampleRate, 11_025, 48_000);
        int normalizedBits = bitsPerSample == 8 ? 8 : 16;

        lock (_stateLock)
        {
            bool deviceChanged = !string.Equals(_deviceId, normalizedDevice, StringComparison.OrdinalIgnoreCase);
            bool formatChanged = _sampleRate != clampedSampleRate || _bitsPerSample != normalizedBits;
            _deviceId = normalizedDevice;
            _channelMode = channelMode;
            _gainPercent = clampedGain;
            _sampleRate = clampedSampleRate;
            _bitsPerSample = normalizedBits;
            if (deviceChanged || formatChanged)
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

    public static void ProcessInputSamples(
        ReadOnlySpan<short> source,
        Span<short> destination,
        ushort channels,
        AudioInputChannelMode channelMode,
        int gainPercent)
    {
        int clampedGain = Math.Clamp(gainPercent, 0, 200);
        int frames = channels == 2 ? Math.Min(source.Length / 2, destination.Length) : Math.Min(source.Length, destination.Length);
        if (clampedGain == 0)
        {
            destination[..frames].Clear();
            return;
        }

        double scale = clampedGain / 100.0;
        if (channels == 2)
        {
            for (int i = 0; i < frames; i++)
            {
                int sample = channelMode switch
                {
                    AudioInputChannelMode.LeftOnly => source[i * 2],
                    AudioInputChannelMode.RightOnly => source[(i * 2) + 1],
                    _ => (source[i * 2] + source[(i * 2) + 1]) >> 1
                };
                destination[i] = clampedGain == 100
                    ? (short)sample
                    : (short)Math.Clamp((int)Math.Round(sample * scale), short.MinValue, short.MaxValue);
            }

            return;
        }

        for (int i = 0; i < frames; i++)
        {
            short sample = source[i];
            destination[i] = clampedGain == 100
                ? sample
                : (short)Math.Clamp((int)Math.Round(sample * scale), short.MinValue, short.MaxValue);
        }
    }

    internal static int ProcessInputBytes(
        ReadOnlySpan<byte> rawBytes,
        int captureChannels,
        AudioInputChannelMode channelMode,
        int gainPercent,
        Span<short> monoDestination)
    {
        int clampedGain = Math.Clamp(gainPercent, 0, 200);
        int channels = captureChannels == 2 ? 2 : 1;
        int frames = channels == 2
            ? Math.Min(rawBytes.Length / 2, monoDestination.Length)
            : Math.Min(rawBytes.Length, monoDestination.Length);
        if (frames <= 0)
        {
            return 0;
        }

        if (clampedGain == 0)
        {
            monoDestination[..frames].Clear();
            return frames;
        }

        double scale = clampedGain / 100.0;
        if (channels == 2)
        {
            for (int i = 0; i < frames; i++)
            {
                int left = (rawBytes[i * 2] - 128) << 8;
                int right = (rawBytes[(i * 2) + 1] - 128) << 8;
                int sample = channelMode switch
                {
                    AudioInputChannelMode.LeftOnly => left,
                    AudioInputChannelMode.RightOnly => right,
                    _ => (left + right) >> 1
                };
                monoDestination[i] = clampedGain == 100
                    ? (short)sample
                    : (short)Math.Clamp((int)Math.Round(sample * scale), short.MinValue, short.MaxValue);
            }

            return frames;
        }

        for (int i = 0; i < frames; i++)
        {
            int sample = (rawBytes[i] - 128) << 8;
            monoDestination[i] = clampedGain == 100
                ? (short)sample
                : (short)Math.Clamp((int)Math.Round(sample * scale), short.MinValue, short.MaxValue);
        }

        return frames;
    }

    private static uint TryOpenWaveIn(uint deviceId, ushort channels, int sampleRate, int bitsPerSample, out IntPtr hWaveIn)
    {
        ushort bytesPerSample = (ushort)(bitsPerSample / 8);
        NativeMethods.WaveFormatEx format = new()
        {
            FormatTag = WaveFormatPcm,
            Channels = channels,
            SamplesPerSec = (uint)sampleRate,
            AvgBytesPerSec = (uint)(sampleRate * channels * bytesPerSample),
            BlockAlign = (ushort)(channels * bytesPerSample),
            BitsPerSample = (ushort)bitsPerSample,
            Size = 0
        };

        return NativeMethods.waveInOpen(
            out hWaveIn,
            deviceId,
            ref format,
            IntPtr.Zero,
            IntPtr.Zero,
            0);
    }

    private void RunAudioLoop(CancellationToken ct)
    {
        short[] monoScratch = [];

        while (!ct.IsCancellationRequested)
        {
            uint targetDeviceId;
            int sampleRate;
            int bitsPerSample;
            lock (_stateLock)
            {
                targetDeviceId = ResolveDeviceId(_deviceId);
                sampleRate = _sampleRate;
                bitsPerSample = _bitsPerSample;
                _reopenRequested = false;
            }

            int samplesPerBuffer = Math.Max(256, sampleRate * BufferDurationMs / 1000);
            if (monoScratch.Length < samplesPerBuffer)
            {
                monoScratch = new short[samplesPerBuffer];
            }

            IntPtr hWaveIn = IntPtr.Zero;
            byte[][] buffers = new byte[BufferCount][];
            GCHandle[] pinnedBuffers = new GCHandle[BufferCount];
            IntPtr[] headerPtrs = new IntPtr[BufferCount];
            int headerSize = Marshal.SizeOf<NativeMethods.WaveHdr>();

            try
            {
                ushort openedChannels = 2;
                uint openResult = TryOpenWaveIn(targetDeviceId, openedChannels, sampleRate, bitsPerSample, out hWaveIn);
                if (openResult != 0)
                {
                    openedChannels = 1;
                    openResult = TryOpenWaveIn(targetDeviceId, openedChannels, sampleRate, bitsPerSample, out hWaveIn);
                }

                if (openResult != 0 && targetDeviceId != WaveMapper)
                {
                    openedChannels = 2;
                    openResult = TryOpenWaveIn(WaveMapper, openedChannels, sampleRate, bitsPerSample, out hWaveIn);
                    if (openResult != 0)
                    {
                        openedChannels = 1;
                        openResult = TryOpenWaveIn(WaveMapper, openedChannels, sampleRate, bitsPerSample, out hWaveIn);
                    }
                }

                if (openResult != 0)
                {
                    return;
                }

                int bytesPerSample = bitsPerSample / 8;
                int bytesPerFrame = openedChannels * bytesPerSample;
                int byteLength = samplesPerBuffer * bytesPerFrame;

                for (int i = 0; i < BufferCount; i++)
                {
                    buffers[i] = new byte[byteLength];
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
                            int recordedBytes = (int)Math.Min(hdr.BytesRecorded, (uint)byteLength);
                            recordedBytes -= recordedBytes % bytesPerFrame;
                            int recordedFrames = recordedBytes / bytesPerFrame;
                            if (!_paused && recordedFrames > 0)
                            {
                                AudioInputChannelMode channelMode;
                                int gainPercent;
                                lock (_stateLock)
                                {
                                    channelMode = _channelMode;
                                    gainPercent = _gainPercent;
                                }

                                if (bitsPerSample == 8)
                                {
                                    int processed = ProcessInputBytes(
                                        buffers[i].AsSpan(0, recordedBytes),
                                        openedChannels,
                                        channelMode,
                                        gainPercent,
                                        monoScratch.AsSpan(0, recordedFrames));
                                    _writeSamples(monoScratch.AsSpan(0, processed));
                                }
                                else
                                {
                                    ReadOnlySpan<short> recordedShorts = MemoryMarshal.Cast<byte, short>(buffers[i].AsSpan(0, recordedBytes));
                                    ProcessInputSamples(
                                        recordedShorts,
                                        monoScratch.AsSpan(0, recordedFrames),
                                        openedChannels,
                                        channelMode,
                                        gainPercent);
                                    _writeSamples(monoScratch.AsSpan(0, recordedFrames));
                                }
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
