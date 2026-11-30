using System.IO;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Abstractions.Tests;

public sealed class MachineViewModelBaseStateTests
{
    [Fact]
    public void SaveToFile_WhenThePowerIsOff_SavesNothing()
    {
        using StateMachine machine = new();
        machine.IsPoweredOn = false;
        string directory = NewDirectory();
        try
        {
            string path = Path.Combine(directory, "off.state");
            Assert.False(machine.SaveStateToFile(path));
            Assert.False(File.Exists(path));
            Assert.Equal(0, machine.Serializations);
            Assert.Empty(machine.Succeeded);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void SaveToFile_WithABlankPath_ReturnsFalseWithoutSerializing()
    {
        using StateMachine machine = new();

        Assert.False(machine.SaveStateToFile("   "));
        Assert.Equal(0, machine.Serializations);
    }

    [Fact]
    public void QuickLoad_WithoutAQuickSave_ReturnsFalse_AndRestoresNothing()
    {
        using StateMachine machine = new();

        Assert.False(machine.QuickLoadState());
        Assert.Equal(0, machine.Restorations);
        Assert.Empty(machine.Succeeded);
    }

    [Fact]
    public void QuickSave_ThenQuickLoad_RestoresTheCapturedState()
    {
        using StateMachine machine = new();

        Assert.True(machine.QuickSaveState());
        Assert.True(machine.HasQuickSave);
        Assert.True(machine.QuickLoadState());

        Assert.Equal("state-1", machine.Restored);
        Assert.Equal(new[] { StateOperation.QuickSave, StateOperation.QuickLoad }, machine.Succeeded);
    }

    [Fact]
    public void ReportedSaveFailure_ReturnsFalse_AndKeepsTheQuickSlot()
    {
        using StateMachine machine = new();
        Assert.True(machine.QuickSaveState());
        machine.CaptureFailure = new InvalidOperationException("cannot snapshot");

        Assert.False(machine.QuickSaveState());

        Assert.True(machine.HasQuickSave);
        Assert.Equal(new[] { StateOperation.QuickSave }, machine.Reported);
        machine.CaptureFailure = null;
        Assert.True(machine.QuickLoadState());
        Assert.Equal("state-1", machine.Restored);
    }

    [Fact]
    public void ReportedLoadFailure_KeepsTheFlagAndTheQuickSlot()
    {
        using StateMachine machine = new();
        Assert.True(machine.QuickSaveState());
        machine.RestoreFailure = new InvalidOperationException("bad state");

        Assert.False(machine.QuickLoadState());

        Assert.True(machine.HasQuickSave);
        machine.RestoreFailure = null;
        Assert.True(machine.QuickLoadState());
        Assert.Equal("state-1", machine.Restored);
    }

    [Fact]
    public void UnreportedException_PropagatesAndChangesNothing()
    {
        using StateMachine machine = new();
        machine.CaptureFailure = new NotSupportedException("not reported by this machine");

        _ = Assert.Throws<NotSupportedException>(() => machine.QuickSaveState());

        Assert.False(machine.HasQuickSave);
        Assert.Empty(machine.Reported);
    }

    [Fact]
    public void SaveToFile_WhenTheMachineCreatesFolders_CreatesTheDirectoryAndWritesTheBytes()
    {
        using StateMachine machine = new();
        string directory = NewDirectory();
        try
        {
            string path = Path.Combine(directory, "nested", "game.state");

            Assert.True(machine.SaveStateToFile(path));

            Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(path));
            Assert.Equal(new[] { StateOperation.SaveFile }, machine.Succeeded);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string NewDirectory()
    {
        string directory = Path.Combine(Path.GetTempPath(), "wpfapp4-state-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(directory);
        return directory;
    }

    private sealed class StateMachine : MachineViewModelBase
    {
        private int _captures;

        public StateMachine() : base(null)
        {
        }

        public override string Title => "state";

        public Exception? CaptureFailure { get; set; }

        public Exception? RestoreFailure { get; set; }

        public int Serializations { get; private set; }

        public int Restorations { get; private set; }

        public string? Restored { get; private set; }

        public List<StateOperation> Succeeded { get; } = [];

        public List<StateOperation> Reported { get; } = [];

        protected override void RefreshDebugger()
        {
        }

        protected override string LoopThreadName => "state-loop";

        protected override double FramePeriodSeconds => 0.001;

        protected override bool StepLoopFrame() => false;

        protected override bool CreatesStateFolder => true;

        protected override object CaptureQuickState()
        {
            if (CaptureFailure is { } failure)
            {
                throw failure;
            }

            _captures++;
            return $"state-{_captures}";
        }

        protected override void RestoreQuickState(object state)
        {
            if (RestoreFailure is { } failure)
            {
                throw failure;
            }

            Restorations++;
            Restored = (string)state;
        }

        protected override byte[] SerializeState(string filePath)
        {
            Serializations++;
            return [1, 2, 3];
        }

        protected override void RestoreStateBytes(string filePath, byte[] data) => Restored = "file";

        protected override void OnStateSucceeded(StateOperation operation, string filePath) => Succeeded.Add(operation);

        protected override bool TryReportStateFailure(StateOperation operation, Exception exception, string filePath)
        {
            if (exception is not InvalidOperationException)
            {
                return false;
            }

            Reported.Add(operation);
            return true;
        }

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
