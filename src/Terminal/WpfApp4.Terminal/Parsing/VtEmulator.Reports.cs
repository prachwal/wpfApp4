namespace WpfApp4.Terminal.Parsing;

public sealed partial class VtEmulator
{
    internal bool UnsolicitedReportsEnabled => _unsolicitedReportsEnabled;

    internal void ReportSetupExit()
    {
        if (!_unsolicitedReportsEnabled) return;
        Span<int> parameters = stackalloc int[1] { 0 };
        DispatchRequestParameters(parameters);
    }

    private bool _unsolicitedReportsEnabled;

    private void DispatchStatus(ReadOnlySpan<int> parameters)
    {
        switch (Parameter(parameters, 0, -1))
        {
            case 5:
                _events.HostOutput("\u001B[0n"u8);
                break;
            case 6:
                SendCursorPositionReport();
                break;
        }
    }

    private void DispatchPrivateStatus(ReadOnlySpan<int> parameters)
    {
        if (Parameter(parameters, 0, -1) == 15) _events.HostOutput("\u001B[?13n"u8);
    }

    private void SendDeviceAttributes() => _events.HostOutput("\u001B[?1;2c"u8);

    private void SendCursorPositionReport()
    {
        Span<byte> response = stackalloc byte[16];
        int index = 0;
        response[index++] = 0x1B;
        response[index++] = (byte)'[';
        int row = _originMode ? _cursorRow - _topMargin + 1 : _cursorRow + 1;
        index = AppendNumber(response, index, row);
        response[index++] = (byte)';';
        index = AppendNumber(response, index, _cursorColumn + 1);
        response[index++] = (byte)'R';
        _events.HostOutput(response[..index]);
    }

    private void DispatchRequestParameters(ReadOnlySpan<int> parameters)
    {
        int request = Parameter(parameters, 0, 0);
        if (request is not (0 or 1)) return;

        _unsolicitedReportsEnabled = request == 0;
        Span<byte> response = stackalloc byte[32];
        int index = 0;
        response[index++] = 0x1B;
        response[index++] = (byte)'[';
        index = AppendNumber(response, index, request == 0 ? 2 : 3);
        response[index++] = (byte)';';
        index = AppendNumber(response, index, _settings.ParityEnabled ? (_settings.ParitySenseEven ? 5 : 4) : 1);
        response[index++] = (byte)';';
        index = AppendNumber(response, index, _settings.BitsPerCharacter == 8 ? 1 : 2);
        response[index++] = (byte)';';
        index = AppendNumber(response, index, BaudCode(_settings.TransmitBaud));
        response[index++] = (byte)';';
        index = AppendNumber(response, index, BaudCode(_settings.ReceiveBaud));
        response[index++] = (byte)';';
        response[index++] = (byte)'1';
        response[index++] = (byte)';';
        response[index++] = (byte)'0';
        response[index++] = (byte)'x';
        _events.HostOutput(response[..index]);
    }

    private void SendAnswerback()
    {
        string answerback = _settings.AnswerbackMessage;
        if (answerback.Length == 0) return;

        Span<byte> bytes = stackalloc byte[20];
        int length = Math.Min(answerback.Length, bytes.Length);
        for (int index = 0; index < length; index++) bytes[index] = (byte)answerback[index];
        _events.HostOutput(bytes[..length]);
    }

    private static int AppendNumber(Span<byte> destination, int offset, int value)
    {
        Span<byte> digits = stackalloc byte[5];
        int count = 0;
        do
        {
            digits[count++] = (byte)('0' + (value % 10));
            value /= 10;
        }
        while (value > 0);

        while (count > 0) destination[offset++] = digits[--count];
        return offset;
    }

    private static int BaudCode(double baud) => baud switch
    {
        50 => 0,
        75 => 8,
        110 => 16,
        134.5 => 24,
        150 => 32,
        200 => 40,
        300 => 48,
        600 => 56,
        1200 => 64,
        1800 => 72,
        2000 => 80,
        2400 => 88,
        3600 => 96,
        4800 => 104,
        9600 => 112,
        19200 => 120,
        _ => 0
    };
}
