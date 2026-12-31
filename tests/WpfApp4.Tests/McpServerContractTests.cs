using WpfApp4.Services.Mcp;
using Xunit;

namespace WpfApp4.Tests;

public sealed class McpServerContractTests
{
    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("http://127.0.0.1:51923", true)]
    [InlineData("http://localhost:3000", true)]
    [InlineData("https://[::1]:8443", true)]
    [InlineData("https://evil.example", false)]
    [InlineData("http://127.0.0.1.evil.example", false)]
    [InlineData("file:///etc/passwd", false)]
    [InlineData("not-a-uri", false)]
    public void IsAllowedOrigin_ShouldAllowOnlyEmptyOrLoopbackHttpOrigins(string? origin, bool expected)
    {
        Assert.Equal(expected, McpServerHostedService.IsAllowedOrigin(origin));
    }

    [Fact]
    public void MaxRequestBodyBytes_ShouldBeFourMegabytes()
    {
        Assert.Equal(4 * 1024 * 1024, McpServerHostedService.MaxRequestBodyBytes);
    }
}
