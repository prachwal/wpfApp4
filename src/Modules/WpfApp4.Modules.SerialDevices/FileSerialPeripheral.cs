using System.IO;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Services;

namespace WpfApp4.Modules.SerialDevices;

/// <summary>
/// Bytes the computer sends are appended to one host file; bytes read from another host file are fed to the computer.
/// Output is append-only and written at line ends, when the stream buffer fills, and when the file is detached. A write
/// that fails (disk full, file removed) closes the output and is shown in <see cref="Status"/>; the emulation keeps running.
/// Input is read to its end and then stops; text appended to it later is sent as well.
/// </summary>
public sealed class FileSerialPeripheral : ISerialPeripheral, ISerialFileDevice
{
    private readonly Lock _gate = new();
    private FileStream? _output;
    private FileStream? _input;
    private string? _outputPath;
    private bool _outputFailed;

    public string? OutputPath
    {
        get
        {
            lock (_gate)
            {
                return _outputPath;
            }
        }
    }

    public string? InputPath
    {
        get
        {
            lock (_gate)
            {
                return _input?.Name;
            }
        }
    }

    public string Status
    {
        get
        {
            lock (_gate)
            {
                var output = _outputPath is null ? "none" : _outputFailed ? $"{Path.GetFileName(_outputPath)} (write failed)" : Path.GetFileName(_outputPath);
                var input = _input is null ? "none" : Path.GetFileName(_input.Name);
                return $"out: {output} · in: {input}";
            }
        }
    }

    public void Receive(byte value)
    {
        lock (_gate)
        {
            if (_output is null)
            {
                return;
            }

            try
            {
                _output.WriteByte(value);
                if (value is (byte)'\r' or (byte)'\n')
                {
                    _output.Flush();
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _output.Dispose();
                _output = null;
                _outputFailed = true;
            }
        }
    }

    public bool TryRead(out byte value)
    {
        lock (_gate)
        {
            if (_input is not null)
            {
                try
                {
                    var next = _input.ReadByte();
                    if (next >= 0)
                    {
                        value = (byte)next;
                        return true;
                    }
                }
                catch (IOException)
                {
                    _input.Dispose();
                    _input = null;
                }
            }

            value = 0;
            return false;
        }
    }

    public bool SetOutputPath(string? path)
    {
        lock (_gate)
        {
            FileStream? opened = null;
            if (!string.IsNullOrEmpty(path))
            {
                try
                {
                    // Append never truncates; FileShare.ReadWrite lets other programs keep using the file.
                    opened = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    return false;
                }
            }

            _output?.Dispose();
            _output = opened;
            _outputPath = opened?.Name;
            _outputFailed = false;
            return true;
        }
    }

    public bool SetInputPath(string? path)
    {
        lock (_gate)
        {
            FileStream? opened = null;
            if (!string.IsNullOrEmpty(path))
            {
                try
                {
                    opened = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    return false;
                }
            }

            _input?.Dispose();
            _input = opened;
            return true;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _output?.Dispose();
            _output = null;
            _input?.Dispose();
            _input = null;
        }
    }
}

public sealed class FileSerialPeripheralFactory : ISerialPeripheralFactory
{
    public string Id => "file";

    public string NameKey => "Serial_Device_File";

    public ISerialPeripheral Create() => new FileSerialPeripheral();
}
