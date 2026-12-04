using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Tests;

public sealed class SingleInstanceServiceTests
{
    private static readonly string[] ExpectedForwardedArgs = ["--open", "doc.txt"];

    [Fact]
    public async Task ListenLoopAsync_WhenPayloadExceedsLimit_DropsPayloadAndContinuesListening()
    {
        string instanceKey = $"Test_{Guid.NewGuid():N}";
        string pipeName = $"WpfApp4_Pipe_{instanceKey}";

        using SingleInstanceService service = new(NullLogger<SingleInstanceService>.Instance, instanceKey);
        Assert.True(service.TryAcquirePrimary(["--initial"]));

        TaskCompletionSource<IReadOnlyList<string>> secondActivation = new(TaskCreationOptions.RunContinuationsAsynchronously);
        service.SecondInstanceActivated += (_, args) => secondActivation.TrySetResult(args);
        service.StartListening();

        // Send an oversized payload (> 64 KiB) which should be rejected without crashing the listener loop.
        await using (NamedPipeClientStream oversizedClient = new(".", pipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly))
        {
            await oversizedClient.ConnectAsync(10000);
            byte[] oversizedPayload = new byte[65 * 1024];
            Array.Fill(oversizedPayload, (byte)'a');
            try
            {
                await oversizedClient.WriteAsync(oversizedPayload);
                await oversizedClient.FlushAsync();
            }
            catch (IOException)
            {
                // Server may close the pipe immediately upon exceeding MaxPayloadBytes.
            }
        }

        Assert.False(secondActivation.Task.IsCompleted);

        // A subsequent valid payload should still be received and parsed.
        await using (NamedPipeClientStream validClient = new(".", pipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly))
        {
            await validClient.ConnectAsync(10000);
            byte[] validBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(ExpectedForwardedArgs));
            await validClient.WriteAsync(validBytes);
            await validClient.FlushAsync();
        }

        IReadOnlyList<string> receivedArgs = await secondActivation.Task.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(ExpectedForwardedArgs, receivedArgs);
    }
}
