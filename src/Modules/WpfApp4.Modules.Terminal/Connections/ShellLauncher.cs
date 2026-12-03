using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace WpfApp4.Modules.Terminal.Connections;

/// <summary>
/// Starts a command line on a pseudo console and returns its input and output as one stream. The page calls it only
/// after the user has ticked the shell consent box and clicked Start; not reachable from MCP.
/// </summary>
public interface ITerminalShellLauncher
{
    Task<Stream> StartAsync(string commandLine, int columns, int rows, CancellationToken cancellationToken);
}

/// <summary>Real launcher: CreatePseudoConsole plus a process with the pseudo console attribute (Windows 10 1809 or later).</summary>
public sealed class ConPtyShellLauncher : ITerminalShellLauncher
{
    public Task<Stream> StartAsync(string commandLine, int columns, int rows, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commandLine);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<Stream>(Start(commandLine, columns, rows));
    }

    private static ConPtyStream Start(string commandLine, int columns, int rows)
    {
        // Pipes: the pseudo console reads 'inputRead' and writes 'outputWrite'; we keep the other two ends.
        if (!ConPtyNative.CreatePipe(out IntPtr inputRead, out IntPtr inputWrite, IntPtr.Zero, 0)
            || !ConPtyNative.CreatePipe(out IntPtr outputRead, out IntPtr outputWrite, IntPtr.Zero, 0))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        var size = new ConPtyNative.Coord { X = (short)columns, Y = (short)rows };
        int hresult = ConPtyNative.CreatePseudoConsole(size, inputRead, outputWrite, 0, out IntPtr pseudoConsole);
        ConPtyNative.CloseHandle(inputRead);
        ConPtyNative.CloseHandle(outputWrite);
        if (hresult != 0)
        {
            ConPtyNative.CloseHandle(inputWrite);
            ConPtyNative.CloseHandle(outputRead);
            throw new InvalidOperationException($"CreatePseudoConsole failed (HRESULT 0x{hresult:X8}).");
        }

        IntPtr attributeList = IntPtr.Zero;
        IntPtr command = IntPtr.Zero;
        try
        {
            IntPtr listSize = IntPtr.Zero;
            ConPtyNative.InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref listSize);
            attributeList = Marshal.AllocHGlobal(listSize);
            if (!ConPtyNative.InitializeProcThreadAttributeList(attributeList, 1, 0, ref listSize)
                || !ConPtyNative.UpdateProcThreadAttribute(attributeList, 0, (IntPtr)ConPtyNative.PseudoConsoleAttribute, pseudoConsole, (IntPtr)IntPtr.Size, IntPtr.Zero, IntPtr.Zero))
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }

            var startup = new ConPtyNative.StartupInfoEx
            {
                Cb = Marshal.SizeOf<ConPtyNative.StartupInfoEx>(),
                AttributeList = attributeList,
            };
            command = Marshal.StringToHGlobalUni(commandLine);
            if (!ConPtyNative.CreateProcess(IntPtr.Zero, command, IntPtr.Zero, IntPtr.Zero, false, ConPtyNative.ExtendedStartupInfoPresent, IntPtr.Zero, IntPtr.Zero, ref startup, out ConPtyNative.ProcessInformation process))
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }

            ConPtyNative.CloseHandle(process.Thread);
            var input = new FileStream(new SafeFileHandle(inputWrite, ownsHandle: true), FileAccess.Write, 1, isAsync: false);
            var output = new FileStream(new SafeFileHandle(outputRead, ownsHandle: true), FileAccess.Read, 4096, isAsync: false);
            return new ConPtyStream(input, output, pseudoConsole, process.Process);
        }
        catch
        {
            ConPtyNative.ClosePseudoConsole(pseudoConsole);
            ConPtyNative.CloseHandle(inputWrite);
            ConPtyNative.CloseHandle(outputRead);
            throw;
        }
        finally
        {
            if (attributeList != IntPtr.Zero)
            {
                ConPtyNative.DeleteProcThreadAttributeList(attributeList);
                Marshal.FreeHGlobal(attributeList);
            }

            if (command != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(command);
            }
        }
    }
}

/// <summary>
/// The shell's input (written) and output (read) as one stream. When the process exits, the pseudo console is closed,
/// which ends the output and so closes the connection.
/// </summary>
internal sealed class ConPtyStream : Stream
{
    private readonly FileStream _input;
    private readonly FileStream _output;
    private readonly IntPtr _pseudoConsole;
    private readonly IntPtr _process;
    private int _disposed;

    public ConPtyStream(FileStream input, FileStream output, IntPtr pseudoConsole, IntPtr process)
    {
        _input = input;
        _output = output;
        _pseudoConsole = pseudoConsole;
        _process = process;
        // The watcher owns the pseudo console and the process handle: it closes them after the shell has exited.
        _ = Task.Run(WaitForExit);
    }

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override void Flush() => _input.Flush();

    public override Task FlushAsync(CancellationToken cancellationToken) => _input.FlushAsync(cancellationToken);

    public override int Read(byte[] buffer, int offset, int count) => _output.Read(buffer, offset, count);

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        _output.ReadAsync(buffer, cancellationToken);

    public override void Write(byte[] buffer, int offset, int count) => _input.Write(buffer, offset, count);

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
        _input.WriteAsync(buffer, cancellationToken);

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (!disposing || Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        // Ending the shell makes the watcher close the pseudo console, which ends the output.
        ConPtyNative.TerminateProcess(_process, 0);
        _input.Dispose();
        _output.Dispose();
        base.Dispose(disposing);
    }

    private void WaitForExit()
    {
        _ = ConPtyNative.WaitForSingleObject(_process, ConPtyNative.Infinite);
        ConPtyNative.ClosePseudoConsole(_pseudoConsole);
        ConPtyNative.CloseHandle(_process);
    }
}
