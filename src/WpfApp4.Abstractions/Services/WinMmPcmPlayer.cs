using System.Globalization;
using System.Runtime.InteropServices;

namespace WpfApp4.Services;

/// <summary>
/// Low-latency quad-buffered WinMM PCM streaming player (44.1 kHz, 16-bit mono, zero external NuGet dependencies)
/// bound to the audio output device, master volume, and mute flag configured in Settings.
/// </summary>
public sealed class WinMmPcmPlayer : IDisposable
{
    public const uint WaveMapper = unchecked((uint)-1);
    private const ushort WaveFormatPcm = 1;
    private const uint WhdrDone = 0x00000001;
    private const uint CallbackEvent = 0x00050000;
    private const int BufferCount = 4;
    private const int BufferDurationMs = 20;

    private readonly Func<Span<short>, int> _readSamples;
    private readonly int _sourceChannels;
    private readonly string _threadName;
    private readonly object _stateLock = new();
    private CancellationTokenSource? _cts;
    private Thread? _audioThread;
    private string _deviceId = IAudioDeviceService.DefaultDeviceId;
    private int _volumePercent = 80;
    private bool _muted;
    private AudioOutputChannelMode _outputChannel = AudioOutputChannelMode.Both;
    private int _outputSampleRate;
    private int _bufferDurationMs = BufferDurationMs;
    private volatile bool _paused;
    private volatile bool _reopenRequested;
    private bool _disposed;

    public WinMmPcmPlayer(Func<Span<short>, int> readSamples, int sampleRate = 44_100, string threadName = "Emulator-Audio", int sourceChannels = 1)
    {
        ArgumentNullException.ThrowIfNull(readSamples);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        if (sourceChannels is not (1 or 2)) throw new ArgumentOutOfRangeException(nameof(sourceChannels));

        _readSamples = readSamples;
        _sourceChannels = sourceChannels;
        _outputSampleRate = Math.Clamp(sampleRate, 11_025, 48_000);
        _threadName = threadName;
    }

    public bool IsRunning => _audioThread is not null;

    public void UpdateSettings(
        string? deviceId,
        int volumePercent,
        bool muted,
        AudioOutputChannelMode outputChannel = AudioOutputChannelMode.Both,
        int sampleRate = 44_100,
        int bufferMs = 20)
    {
        string normalizedDevice = string.IsNullOrWhiteSpace(deviceId)
            ? IAudioDeviceService.DefaultDeviceId
            : deviceId;
        int clampedVolume = Math.Clamp(volumePercent, 0, 100);
        int clampedSampleRate = Math.Clamp(sampleRate, 11_025, 48_000);
        int clampedBufferMs = Math.Clamp(bufferMs, 10, 100);

        lock (_stateLock)
        {
            bool deviceChanged = !string.Equals(_deviceId, normalizedDevice, StringComparison.OrdinalIgnoreCase);
            bool wasStereo = _outputChannel != AudioOutputChannelMode.Both;
            bool isStereo = outputChannel != AudioOutputChannelMode.Both;
            bool formatChanged = _outputSampleRate != clampedSampleRate || _bufferDurationMs != clampedBufferMs;
            _deviceId = normalizedDevice;
            _volumePercent = clampedVolume;
            _muted = muted;
            _outputChannel = outputChannel;
            _outputSampleRate = clampedSampleRate;
            _bufferDurationMs = clampedBufferMs;
            if (deviceChanged || wasStereo != isStereo || formatChanged)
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
                Priority = ThreadPriority.Highest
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

        if (deviceId.StartsWith("winmm:", StringComparison.OrdinalIgnoreCase)
            && uint.TryParse(deviceId.AsSpan(6), CultureInfo.InvariantCulture, out uint parsed))
        {
            return parsed;
        }

        return WaveMapper;
    }

    public static void ApplyVolume(Span<short> buffer, int volumePercent, bool muted)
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

    public static void ExpandMonoToStereo(ReadOnlySpan<short> mono, Span<short> stereo, AudioOutputChannelMode outputChannel)
    {
        int frames = Math.Min(mono.Length, stereo.Length / 2);
        switch (outputChannel)
        {
            case AudioOutputChannelMode.Left:
                for (int i = 0; i < frames; i++)
                {
                    stereo[i * 2] = mono[i];
                    stereo[(i * 2) + 1] = 0;
                }

                break;

            case AudioOutputChannelMode.Right:
                for (int i = 0; i < frames; i++)
                {
                    stereo[i * 2] = 0;
                    stereo[(i * 2) + 1] = mono[i];
                }

                break;

            default:
                for (int i = 0; i < frames; i++)
                {
                    short sample = mono[i];
                    stereo[i * 2] = sample;
                    stereo[(i * 2) + 1] = sample;
                }

                break;
        }
    }

    public static void ApplyStereoChannelMode(Span<short> interleaved, AudioOutputChannelMode outputChannel)
    {
        if (outputChannel == AudioOutputChannelMode.Both) return;
        for (int i = 0; i + 1 < interleaved.Length; i += 2)
        {
            if (outputChannel == AudioOutputChannelMode.Left) interleaved[i + 1] = 0;
            else interleaved[i] = 0;
        }
    }

    private static uint TryOpenWaveOut(uint targetDeviceId, ushort channels, int sampleRate, IntPtr callbackEventHandle, out IntPtr hWaveOut)
    {
        NativeMethods.WaveFormatEx format = new()
        {
            FormatTag = WaveFormatPcm,
            Channels = channels,
            SamplesPerSec = (uint)sampleRate,
            AvgBytesPerSec = (uint)(sampleRate * channels * sizeof(short)),
            BlockAlign = (ushort)(channels * sizeof(short)),
            BitsPerSample = 16,
            Size = 0
        };

        uint flags = callbackEventHandle != IntPtr.Zero ? CallbackEvent : 0u;
        uint openResult = NativeMethods.waveOutOpen(
            out hWaveOut,
            targetDeviceId,
            ref format,
            callbackEventHandle,
            IntPtr.Zero,
            flags);

        if (openResult != 0 && targetDeviceId != WaveMapper)
        {
            openResult = NativeMethods.waveOutOpen(
                out hWaveOut,
                WaveMapper,
                ref format,
                callbackEventHandle,
                IntPtr.Zero,
                flags);
        }

        return openResult;
    }

    private void RunAudioLoop(CancellationToken ct)
    {
        short[] monoScratch = [];
        short[] stereoScratch = [];

        while (!ct.IsCancellationRequested)
        {
            uint targetDeviceId;
            bool useStereo;
            int sampleRate;
            int bufferDurationMs;
            lock (_stateLock)
            {
                targetDeviceId = ResolveDeviceId(_deviceId);
                useStereo = _sourceChannels == 2 || _outputChannel != AudioOutputChannelMode.Both;
                sampleRate = _outputSampleRate;
                bufferDurationMs = _bufferDurationMs;
                _reopenRequested = false;
            }

            int samplesPerBuffer = Math.Max(256, sampleRate * bufferDurationMs / 1000);
            if (monoScratch.Length < samplesPerBuffer)
            {
                monoScratch = new short[samplesPerBuffer];
            }
            if (stereoScratch.Length < samplesPerBuffer * 2)
            {
                stereoScratch = new short[samplesPerBuffer * 2];
            }

            Span<short> monoScratchSpan = monoScratch.AsSpan(0, samplesPerBuffer);

            IntPtr hWaveOut = IntPtr.Zero;
            short[][] buffers = new short[BufferCount][];
            GCHandle[] pinnedBuffers = new GCHandle[BufferCount];
            IntPtr[] headerPtrs = new IntPtr[BufferCount];
            int headerSize = Marshal.SizeOf<NativeMethods.WaveHdr>();
            int flagsOffset = (int)Marshal.OffsetOf<NativeMethods.WaveHdr>(nameof(NativeMethods.WaveHdr.Flags));
            using AutoResetEvent bufferEvent = new(false);
            WaitHandle[] waitHandles = [bufferEvent, ct.WaitHandle];

            try
            {
                ushort openedChannels = useStereo ? (ushort)2 : (ushort)1;
                IntPtr eventHandle = bufferEvent.SafeWaitHandle.DangerousGetHandle();
                uint openResult = TryOpenWaveOut(targetDeviceId, openedChannels, sampleRate, eventHandle, out hWaveOut);
                if (openResult != 0 && openedChannels == 2)
                {
                    openedChannels = 1;
                    openResult = TryOpenWaveOut(targetDeviceId, openedChannels, sampleRate, eventHandle, out hWaveOut);
                }

                if (openResult != 0)
                {
                    Thread.Sleep(250);
                    continue;
                }

                int bufferSamples = samplesPerBuffer * openedChannels;
                int byteLength = bufferSamples * sizeof(short);

                for (int i = 0; i < BufferCount; i++)
                {
                    buffers[i] = new short[bufferSamples];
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
                    FillBuffer(buffers[i], monoScratchSpan, stereoScratch.AsSpan(0, samplesPerBuffer * 2), openedChannels);
                    _ = NativeMethods.waveOutWrite(hWaveOut, headerPtrs[i], (uint)headerSize);
                }

                while (!ct.IsCancellationRequested && !_reopenRequested)
                {
                    bool submittedAny = false;
                    for (int i = 0; i < BufferCount; i++)
                    {
                        uint flags = (uint)Marshal.ReadInt32(headerPtrs[i], flagsOffset);
                        if ((flags & WhdrDone) != 0)
                        {
                            FillBuffer(buffers[i], monoScratchSpan, stereoScratch.AsSpan(0, samplesPerBuffer * 2), openedChannels);
                            _ = NativeMethods.waveOutWrite(hWaveOut, headerPtrs[i], (uint)headerSize);
                            submittedAny = true;
                        }
                    }

                    if (!submittedAny)
                    {
                        _ = WaitHandle.WaitAny(waitHandles, 20);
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

    private void FillBuffer(short[] buffer, Span<short> monoScratch, Span<short> stereoScratch, ushort channels)
    {
        if (_paused)
        {
            Array.Clear(buffer);
            return;
        }

        int vol;
        bool muted;
        AudioOutputChannelMode channelMode;
        lock (_stateLock)
        {
            vol = _volumePercent;
            muted = _muted;
            channelMode = _outputChannel;
        }

        if (channels == 1 && _sourceChannels == 1)
        {
            int read = Math.Clamp(_readSamples(buffer), 0, buffer.Length);
            if (read < buffer.Length) FadeTailMono(buffer, read);
            ApplyVolume(buffer, vol, muted);
            return;
        }

        if (_sourceChannels == 2)
        {
            Span<short> source = channels == 2 ? buffer.AsSpan() : stereoScratch;
            int filled = Math.Clamp(_readSamples(source), 0, source.Length / 2) * 2;
            if (filled < source.Length) FadeTailStereo(source, filled);
            ApplyVolume(source, vol, muted);
            if (channels == 2) ApplyStereoChannelMode(source, channelMode);
            else
            {
                int selected = channelMode == AudioOutputChannelMode.Right ? 1 : 0;
                for (int i = 0; i < buffer.Length; i++) buffer[i] = source[i * 2 + selected];
            }
            return;
        }

        int monoRead = Math.Clamp(_readSamples(monoScratch), 0, monoScratch.Length);
        if (monoRead < monoScratch.Length) FadeTailMono(monoScratch, monoRead);
        ApplyVolume(monoScratch, vol, muted);
        ExpandMonoToStereo(monoScratch, buffer, channelMode);
    }

    private static void FadeTailMono(Span<short> buffer, int read)
    {
        if (read <= 0) { buffer.Clear(); return; }
        int last = buffer[read - 1];
        for (int i = read; i < buffer.Length; i++)
        {
            last = (last * 255) >> 8;
            buffer[i] = (short)last;
        }
    }

    private static void FadeTailStereo(Span<short> buffer, int filled)
    {
        if (filled < 2) { buffer.Clear(); return; }
        int lastL = buffer[filled - 2], lastR = buffer[filled - 1];
        for (int i = filled; i + 1 < buffer.Length; i += 2)
        {
            lastL = (lastL * 255) >> 8;
            lastR = (lastR * 255) >> 8;
            buffer[i] = (short)lastL;
            buffer[i + 1] = (short)lastR;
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
