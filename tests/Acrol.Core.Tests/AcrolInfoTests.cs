using Acrol.Core;

namespace Acrol.Core.Tests;

public class AcrolInfoTests
{
    [Fact]
    public void SpecVersion_is_major_dot_minor()
    {
        Assert.Matches(@"^\d+\.\d+$", AcrolInfo.SpecVersion);
    }
}
