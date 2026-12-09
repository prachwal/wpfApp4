using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace WpfApp4.Services;

/// <summary>
/// Thread-safe, zero-allocation 16-bit mono PCM WAV recorder capturing live audio from any emulator stream.
/// </summary>
public sealed class WavStreamRecorder : IDisposable
{
    private readonly object _lock = new();
    private FileStream? _stream;
    private long _dataBytesWritten;
    private int _sampleRate = 44_100;
    private int _channels = 1;

    public bool IsRecording
    {
        get
        {
            lock (_lock) return _stream is not null;
        }
    }

    public string? CurrentFilePath { get; private set; }

    public double RecordedSeconds
    {
        get
        {
            lock (_lock)
            {
                return _sampleRate > 0 ? _dataBytesWritten / (2.0 * _sampleRate * _channels) : 0.0;
            }
        }
    }

    public void Start(string filePath, int sampleRate = 44_100, int channels = 1)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        if (channels is not (1 or 2)) throw new ArgumentOutOfRangeException(nameof(channels));

        lock (_lock)
        {
            StopUnsafe();
            string fullPath = Path.GetFullPath(filePath);
            string? dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            _stream = new FileStream(fullPath, FileMode.Create, FileAccess.ReadWrite, FileShare.Read);
            _sampleRate = sampleRate;
            _channels = channels;
            _dataBytesWritten = 0;
            CurrentFilePath = fullPath;
            WriteHeader(_stream, sampleRate, channels, 0);
        }
    }

    public void WriteSamples(ReadOnlySpan<short> samples)
    {
        if (samples.IsEmpty) return;

        lock (_lock)
        {
            if (_stream is null) return;

            ReadOnlySpan<byte> bytes = MemoryMarshal.AsBytes(samples);
            _stream.Write(bytes);
            _dataBytesWritten += bytes.Length;
        }
    }

    public string? Stop()
    {
        lock (_lock)
        {
            return StopUnsafe();
        }
    }

    public void Dispose() => Stop();

    private string? StopUnsafe()
    {
        if (_stream is null) return null;

        string? path = CurrentFilePath;
        try
        {
            _stream.Seek(0, SeekOrigin.Begin);
            WriteHeader(_stream, _sampleRate, _channels, (uint)Math.Min(_dataBytesWritten, uint.MaxValue - 36));
            _stream.Flush();
        }
        finally
        {
            _stream.Dispose();
            _stream = null;
        }

        return path;
    }

    private static void WriteHeader(Stream stream, int sampleRate, int channels, uint dataBytes)
    {
        using BinaryWriter bw = new(stream, Encoding.ASCII, leaveOpen: true);
        bw.Write("RIFF"u8);
        bw.Write(36u + dataBytes);
        bw.Write("WAVE"u8);
        bw.Write("fmt "u8);
        bw.Write(16u);                      // PCM subchunk size
        bw.Write((ushort)1);                // PCM format
        bw.Write((ushort)channels);
        bw.Write((uint)sampleRate);
        bw.Write((uint)(sampleRate * channels * sizeof(short)));
        bw.Write((ushort)(channels * sizeof(short)));
        bw.Write((ushort)16);               // BitsPerSample
        bw.Write("data"u8);
        bw.Write(dataBytes);
    }
}
