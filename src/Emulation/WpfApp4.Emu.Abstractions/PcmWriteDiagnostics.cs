namespace WpfApp4.Emu.Abstractions;

/// <summary>Opt-in producer write counters; histogram buckets are 1, 2–8, 9–32, 33–128, 129–512, 513–2048, 2049–8192, and 8193+ samples.</summary>
public readonly record struct PcmWriteDiagnostics(long ScalarWriteCalls, long SpanWriteCalls, long Samples, long[] SpanBlockHistogram);

/// <summary>Optional low-level opt-in PCM producer diagnostics, independent of the UI or machine type.</summary>
public interface IPcmWriteDiagnosticsSource
{
    void SetPcmWriteDiagnostics(bool enabled, bool reset);
    PcmWriteDiagnostics GetPcmWriteDiagnostics();
}
