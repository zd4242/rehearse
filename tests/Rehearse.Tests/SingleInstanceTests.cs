using Rehearse.Core;

namespace Rehearse.Tests;

public sealed class SingleInstanceTests
{
    [Fact]
    public void NameForNormalizesCaseAndTrailingSeparators()
    {
        var a = SingleInstance.NameFor(@"C:\Users\Test\AppData\Roaming\Rehearse\");
        var b = SingleInstance.NameFor(@"c:\users\test\appdata\roaming\rehearse");
        var other = SingleInstance.NameFor(@"C:\Users\Test\AppData\Roaming\Rehearse-Other");

        Assert.Equal(a, b);
        Assert.NotEqual(a, other);
    }

    [Fact]
    public void TryBecomePrimaryAllowsOnlyOneHolderAtATime()
    {
        var name = "RehearseTest-" + Guid.NewGuid().ToString("N");
        using var first = SingleInstance.TryBecomePrimary(name);
        Assert.NotNull(first);

        using var second = SingleInstance.TryBecomePrimary(name);
        Assert.Null(second);
    }
}
