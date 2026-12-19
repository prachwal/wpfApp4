using Xunit;
using WpfApp4.Modules.Mtx;

namespace WpfApp4.Modules.Mtx.Tests;

public class MtxModuleTests
{
    [Fact]
    public void MtxModule_HasCorrectIdAndOrder()
    {
        var module = new MtxModule();
        Assert.Equal("mtx", MtxModule.ModuleId);
        Assert.Equal("mtx", module.Presentation.Id);
        Assert.Equal(81, module.Presentation.Order);
    }
}
