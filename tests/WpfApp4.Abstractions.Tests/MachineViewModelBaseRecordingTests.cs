using System.IO;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Abstractions.Tests;

public sealed class MachineViewModelBaseRecordingTests
{
    [Fact]
    public void StartWavRecording_WhenTheFileCannotBeOpened_ReturnsFalse_DoesNotRecord_AndReportsTheFailure()
    {
        RecordingMachine machine = new(new FailingSession());

        Assert.False(machine.StartWavRecording("missing-folder/out.wav"));
        Assert.False(machine.IsRecordingWav);
        Assert.Equal("missing-folder/out.wav", machine.FailedPath);
        Assert.IsType<IOException>(machine.FailedException);
    }

    private sealed class FailingSession : IWavRecordingSession
    {
        public bool IsRecordingWav => false;

        public void StartWavRecording(string filePath) => throw new IOException("disk full");

        public string? StopWavRecording() => null;
    }

    private sealed class RecordingMachine : MachineViewModelBase
    {
        private readonly IWavRecordingSession _session;

        public RecordingMachine(IWavRecordingSession session) : base(null)
        {
            _session = session;
        }

        public override string Title => "recording";

        protected override object CaptureQuickState() => throw new NotSupportedException();

        protected override void RestoreQuickState(object state) => throw new NotSupportedException();

        protected override byte[] SerializeState(string filePath) => throw new NotSupportedException();

        protected override void RestoreStateBytes(string filePath, byte[] data) => throw new NotSupportedException();

        protected override void OnStateSucceeded(StateOperation operation, string filePath) => throw new NotSupportedException();

        protected override void RefreshDebugger()
        {
        }

        public string? FailedPath { get; private set; }

        public Exception? FailedException { get; private set; }

        protected override IWavRecordingSession? WavSession => _session;

        protected override void OnWavFailed(Exception exception, string filePath)
        {
            FailedPath = filePath;
            FailedException = exception;
        }

        protected override string LoopThreadName => "recording-loop";

        protected override double FramePeriodSeconds => 0.001;

        protected override bool StepLoopFrame() => false;

        protected override bool TryCopyPublishedFrame(ref long version, ref uint[] destination, out int width, out int height)
        {
            width = 0;
            height = 0;
            return false;
        }

        protected override bool TryCopyFrameForCapture(out uint[] pixels, out int width, out int height)
        {
            pixels = [];
            width = 0;
            height = 0;
            return false;
        }
    }
}
