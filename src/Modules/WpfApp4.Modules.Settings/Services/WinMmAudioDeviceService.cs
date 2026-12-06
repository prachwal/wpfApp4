using System.Globalization;
using System.Runtime.InteropServices;
using WpfApp4.Services;

namespace WpfApp4.Modules.Settings.Services;

/// <summary>
/// Native Windows WinMM audio output device enumerator and test-tone synthesizer.
/// Zero external NuGet dependencies.
/// </summary>
public sealed class WinMmAudioDeviceService : IAudioDeviceService
{
    private const uint WaveMapper = unchecked((uint)-1);
    private const ushort WaveFormatPcm = 1;

    public IReadOnlyList<AudioOutputDeviceInfo> GetOutputDevices()
    {
        List<AudioOutputDeviceInfo> devices =
        [
            new AudioOutputDeviceInfo(
                IAudioDeviceService.DefaultDeviceId,
                -1,
                "System Default (Wave Mapper)",
                2,
                IsDefault: true)
        ];

        uint count;
        try
        {
            count = NativeMethods.waveOutGetNumDevs();
        }
        catch (DllNotFoundException)
        {
            return devices;
        }

        uint structSize = (uint)Marshal.SizeOf<NativeMethods.WaveOutCaps>();
        for (uint i = 0; i < count; i++)
        {
            if (NativeMethods.waveOutGetDevCaps(new UIntPtr(i), out NativeMethods.WaveOutCaps caps, structSize) == 0)
            {
                string name = string.IsNullOrWhiteSpace(caps.ProductName)
                    ? string.Create(CultureInfo.InvariantCulture, $"Audio Output #{i + 1}")
                    : caps.ProductName.Trim();

                devices.Add(new AudioOutputDeviceInfo(
                    string.Create(CultureInfo.InvariantCulture, $"winmm:{i}"),
                    (int)i,
                    name,
                    Math.Max(1, (int)caps.Channels),
                    IsDefault: false));
            }
        }

        return devices;
    }

    public IReadOnlyList<AudioInputDeviceInfo> GetInputDevices()
    {
        List<AudioInputDeviceInfo> devices =
        [
            new AudioInputDeviceInfo(
                IAudioDeviceService.DefaultDeviceId,
                -1,
                "System Default (Wave Mapper)",
                1,
                IsDefault: true)
        ];

        uint count;
        try
        {
            count = NativeMethods.waveInGetNumDevs();
        }
        catch (DllNotFoundException)
        {
            return devices;
        }

        uint structSize = (uint)Marshal.SizeOf<NativeMethods.WaveInCaps>();
        for (uint i = 0; i < count; i++)
        {
            if (NativeMethods.waveInGetDevCaps(new UIntPtr(i), out NativeMethods.WaveInCaps caps, structSize) == 0)
            {
                string name = string.IsNullOrWhiteSpace(caps.ProductName)
                    ? string.Create(CultureInfo.InvariantCulture, $"Audio Input #{i + 1}")
                    : caps.ProductName.Trim();

                devices.Add(new AudioInputDeviceInfo(
                    string.Create(CultureInfo.InvariantCulture, $"winmm-in:{i}"),
                    (int)i,
                    name,
                    Math.Max(1, (int)caps.Channels),
                    IsDefault: false));
            }
        }

        return devices;
    }

    public Task PlayTestToneAsync(string? deviceId, int volumePercent, CancellationToken cancellationToken = default)
    {
        int clampedVolume = Math.Clamp(volumePercent, 0, 100);
        if (clampedVolume == 0)
        {
            return Task.CompletedTask;
        }

        uint targetDeviceId = ResolveDeviceId(deviceId);
        return Task.Run(() => PlayToneCore(targetDeviceId, clampedVolume, cancellationToken), cancellationToken);
    }

    private static uint ResolveDeviceId(string? deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId) || string.Equals(deviceId, IAudioDeviceService.DefaultDeviceId, StringComparison.OrdinalIgnoreCase))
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

    private static void PlayToneCore(uint deviceId, int volumePercent, CancellationToken cancellationToken)
    {
        const int sampleRate = 44100;
        const int durationMs = 240;
        int sampleCount = sampleRate * durationMs / 1000;
        short[] pcm = new short[sampleCount];

        double gain = (volumePercent / 100.0) * 0.35 * short.MaxValue;
        // Two-note retro chime (A4 440 Hz -> E5 659.25 Hz)
        int split = sampleCount / 2;
        for (int i = 0; i < sampleCount; i++)
        {
            double freq = i < split ? 440.0 : 659.25;
            double env = 1.0;
            int local = i < split ? i : i - split;
            int localLen = i < split ? split : sampleCount - split;
            if (local < 400)
            {
                env = local / 400.0;
            }
            else if (local > localLen - 600)
            {
                env = Math.Max(0.0, (localLen - local) / 600.0);
            }

            double sample = Math.Sin(2.0 * Math.PI * freq * i / sampleRate) * gain * env;
            pcm[i] = (short)Math.Clamp(sample, short.MinValue, short.MaxValue);
        }

        NativeMethods.WaveFormatEx format = new()
        {
            FormatTag = WaveFormatPcm,
            Channels = 1,
            SamplesPerSec = sampleRate,
            AvgBytesPerSec = sampleRate * sizeof(short),
            BlockAlign = sizeof(short),
            BitsPerSample = 16,
            Size = 0
        };

        if (NativeMethods.waveOutOpen(out nint hWaveOut, deviceId, ref format, 0, 0, 0) != 0)
        {
            return;
        }

        GCHandle handle = GCHandle.Alloc(pcm, GCHandleType.Pinned);
        try
        {
            NativeMethods.WaveHdr header = new()
            {
                Data = handle.AddrOfPinnedObject(),
                BufferLength = (uint)(pcm.Length * sizeof(short)),
                Flags = 0
            };

            uint hdrSize = (uint)Marshal.SizeOf<NativeMethods.WaveHdr>();
            if (NativeMethods.waveOutPrepareHeader(hWaveOut, ref header, hdrSize) == 0)
            {
                try
                {
                    if (NativeMethods.waveOutWrite(hWaveOut, ref header, hdrSize) == 0)
                    {
                        int waited = 0;
                        while ((header.Flags & 0x00000001u) == 0 && waited < 600 && !cancellationToken.IsCancellationRequested)
                        {
                            Thread.Sleep(15);
                            waited += 15;
                        }
                    }
                }
                finally
                {
                    _ = NativeMethods.waveOutReset(hWaveOut);
                    _ = NativeMethods.waveOutUnprepareHeader(hWaveOut, ref header, hdrSize);
                }
            }
        }
        finally
        {
            handle.Free();
            _ = NativeMethods.waveOutClose(hWaveOut);
        }
    }

    private static class NativeMethods
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct WaveOutCaps
        {
            public ushort Mid;
            public ushort Pid;
            public uint DriverVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string ProductName;
            public uint Formats;
            public ushort Channels;
            public ushort Reserved1;
            public uint Support;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct WaveInCaps
        {
            public ushort Mid;
            public ushort Pid;
            public uint DriverVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string ProductName;
            public uint Formats;
            public ushort Channels;
            public ushort Reserved1;
        }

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
            public nint Data;
            public uint BufferLength;
            public uint BytesRecorded;
            public nint User;
            public uint Flags;
            public uint Loops;
            public nint Next;
            public nint Reserved;
        }

        [DllImport("winmm.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern uint waveOutGetNumDevs();

        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern uint waveOutGetDevCaps(UIntPtr uDeviceID, out WaveOutCaps pwoc, uint cbwoc);

        [DllImport("winmm.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern uint waveOutOpen(out nint phwo, uint uDeviceID, ref WaveFormatEx pwfx, nint dwCallback, nint dwInstance, uint fdwOpen);

        [DllImport("winmm.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern uint waveOutPrepareHeader(nint hwo, ref WaveHdr pwh, uint cbwh);

        [DllImport("winmm.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern uint waveOutWrite(nint hwo, ref WaveHdr pwh, uint cbwh);

        [DllImport("winmm.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern uint waveOutUnprepareHeader(nint hwo, ref WaveHdr pwh, uint cbwh);

        [DllImport("winmm.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern uint waveOutReset(nint hwo);

        [DllImport("winmm.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern uint waveOutClose(nint hwo);

        [DllImport("winmm.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern uint waveInGetNumDevs();

        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern uint waveInGetDevCaps(UIntPtr uDeviceID, out WaveInCaps pwic, uint cbwic);
    }
}
