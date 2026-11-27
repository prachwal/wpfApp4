using System.Globalization;
using System.Runtime.InteropServices;
using WpfApp4.Services;

namespace WpfApp4.Modules.Music.Services;

/// <summary>
/// Quad-buffered WinMM PCM streaming player (44.1 kHz, 16-bit mono) for <see cref="WpfApp4.Emu.Music.Contracts.IMusicPlayer"/>
/// bound to Settings (<see cref="WpfApp4.Configuration.UserSettings.AudioDeviceId"/>, volume, mute).
/// </summary>
public sealed class WinMmMusicStreamPlayer : IDisposable
{
    private const uint WaveMapper = unchecked((uint)-1);
    private const ushort WaveFormatPcm = 1;
    private const uint WhdrDone = 0x00000001;
    private const int BufferCount = 4;
    private const int BufferDurationMs = 20;

    private readonly Action<short[], int> _fillBuffer;
    private readonly int _sampleRate;
    private readonly object _stateLock = new();
    private CancellationTokenSource? _cts;
    private Thread? _audioThread;
    private string _deviceId = IAudioDeviceService.DefaultDeviceId;
    private int _volumePercent = 80;
    private bool _muted;
    private volatile bool _paused = true;
    private volatile bool _reopenRequested;
    private bool _disposed;

    public WinMmMusicStreamPlayer(Action<short[], int> fillBuffer, int sampleRate = 44_100)
    {
        ArgumentNullException.ThrowIfNull(fillBuffer);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        _fillBuffer = fillBuffer;
        _sampleRate = sampleRate;
    }

    public void UpdateSettings(string? deviceId, int volumePercent, bool muted)
    {
        string normalized = string.IsNullOrWhiteSpace(deviceId) ? IAudioDeviceService.DefaultDeviceId : deviceId;
        int clamped = Math.Clamp(volumePercent, 0, 100);
        lock (_stateLock)
        {
            bool changed = !string.Equals(_deviceId, normalized, StringComparison.OrdinalIgnoreCase);
            _deviceId = normalized;
            _volumePercent = clamped;
            _muted = muted;
            if (changed) _reopenRequested = true;
        }
    }

    public void SetPaused(bool paused) => _paused = paused;

    public void Start()
    {
        lock (_stateLock)
        {
            if (_disposed || _audioThread is not null) return;
            CancellationTokenSource cts = new();
            _cts = cts;
            CancellationToken ct = cts.Token;
            Thread thread = new(() => RunLoop(ct))
            {
                Name = "Music-WinMmAudio",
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
                thread.Join(500);
            }

            cts.Dispose();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
    }

    private static uint ResolveDeviceId(string? deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId) || string.Equals(deviceId, IAudioDeviceService.DefaultDeviceId, StringComparison.OrdinalIgnoreCase))
            return WaveMapper;
        if (deviceId.StartsWith("winmm:", StringComparison.OrdinalIgnoreCase) && uint.TryParse(deviceId.AsSpan(6), CultureInfo.InvariantCulture, out uint parsed))
            return parsed;
        return WaveMapper;
    }

    private void RunLoop(CancellationToken ct)
    {
        int samplesPerBuffer = Math.Max(256, _sampleRate * BufferDurationMs / 1000);
        int byteLength = samplesPerBuffer * sizeof(short);

        while (!ct.IsCancellationRequested)
        {
            uint targetDevice;
            lock (_stateLock)
            {
                targetDevice = ResolveDeviceId(_deviceId);
                _reopenRequested = false;
            }

            IntPtr hWaveOut = IntPtr.Zero;
            short[][] buffers = new short[BufferCount][];
            GCHandle[] pinned = new GCHandle[BufferCount];
            IntPtr[] headers = new IntPtr[BufferCount];
            int headerSize = Marshal.SizeOf<NativeMethods.WaveHdr>();

            try
            {
                NativeMethods.WaveFormatEx fmt = new()
                {
                    FormatTag = WaveFormatPcm,
                    Channels = 1,
                    SamplesPerSec = (uint)_sampleRate,
                    AvgBytesPerSec = (uint)(_sampleRate * sizeof(short)),
                    BlockAlign = sizeof(short),
                    BitsPerSample = 16
                };

                uint res = NativeMethods.waveOutOpen(out hWaveOut, targetDevice, ref fmt, IntPtr.Zero, IntPtr.Zero, 0);
                if (res != 0 && targetDevice != WaveMapper)
                    res = NativeMethods.waveOutOpen(out hWaveOut, WaveMapper, ref fmt, IntPtr.Zero, IntPtr.Zero, 0);
                if (res != 0)
                {
                    Thread.Sleep(250);
                    continue;
                }

                for (int i = 0; i < BufferCount; i++)
                {
                    buffers[i] = new short[samplesPerBuffer];
                    pinned[i] = GCHandle.Alloc(buffers[i], GCHandleType.Pinned);
                    headers[i] = Marshal.AllocHGlobal(headerSize);
                    NativeMethods.WaveHdr hdr = new() { Data = pinned[i].AddrOfPinnedObject(), BufferLength = (uint)byteLength };
                    Marshal.StructureToPtr(hdr, headers[i], false);
                    _ = NativeMethods.waveOutPrepareHeader(hWaveOut, headers[i], (uint)headerSize);
                    ProduceBuffer(buffers[i], samplesPerBuffer);
                    _ = NativeMethods.waveOutWrite(hWaveOut, headers[i], (uint)headerSize);
                }

                while (!ct.IsCancellationRequested && !_reopenRequested)
                {
                    bool wrote = false;
                    for (int i = 0; i < BufferCount; i++)
                    {
                        NativeMethods.WaveHdr hdr = Marshal.PtrToStructure<NativeMethods.WaveHdr>(headers[i]);
                        if ((hdr.Flags & WhdrDone) != 0)
                        {
                            ProduceBuffer(buffers[i], samplesPerBuffer);
                            _ = NativeMethods.waveOutWrite(hWaveOut, headers[i], (uint)headerSize);
                            wrote = true;
                        }
                    }

                    if (!wrote) Thread.Sleep(4);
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
                        if (headers[i] != IntPtr.Zero)
                            _ = NativeMethods.waveOutUnprepareHeader(hWaveOut, headers[i], (uint)headerSize);
                    _ = NativeMethods.waveOutClose(hWaveOut);
                }

                for (int i = 0; i < BufferCount; i++)
                {
                    if (headers[i] != IntPtr.Zero) Marshal.FreeHGlobal(headers[i]);
                    if (pinned[i].IsAllocated) pinned[i].Free();
                }
            }
        }
    }

    private void ProduceBuffer(short[] buffer, int count)
    {
        if (_paused)
        {
            Array.Clear(buffer, 0, count);
            return;
        }

        int vol;
        bool muted;
        lock (_stateLock)
        {
            vol = _volumePercent;
            muted = _muted;
        }

        _fillBuffer(buffer, count);

        if (muted || vol <= 0)
        {
            Array.Clear(buffer, 0, count);
            return;
        }

        if (vol < 100)
        {
            int scale = (vol * 32768) / 100;
            for (int i = 0; i < count; i++)
                buffer[i] = (short)((buffer[i] * scale) >> 15);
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
        internal static extern uint waveOutOpen(out IntPtr hWaveOut, uint uDeviceID, ref WaveFormatEx lpFormat, IntPtr dwCallback, IntPtr dwInstance, uint fdwOpen);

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
