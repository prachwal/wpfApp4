using System.Collections.Concurrent;
using System.Diagnostics;

namespace WpfApp4.Emu.Runtime.Debugging;

internal static class ObserverExceptionReporter
{
    private static readonly ConcurrentDictionary<Type, byte> ReportedTypes = new();

    public static void Report(Exception exception)
    {
        if (ReportedTypes.TryAdd(exception.GetType(), 0))
        {
            Trace.TraceError("Emulation observer threw {0}: {1}", exception.GetType().FullName, exception.Message);
        }
    }
}
