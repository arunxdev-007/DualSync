using DualSync.Desktop;

namespace DualSync.Desktop.Tests;

public sealed class DeviceListTests
{
    private const string Snapshot = """
        [{"Id":"main","Name":"Default","IsDefault":true},
         {"Id":"extra 1","Name":"Speakers","IsDefault":false},
         {"Id":"extra 2","Name":"Speakers","IsDefault":false}]
        """;

    [Fact]
    public void RoutesByExactIdentityInSelectionOrder()
    {
        var devices = new DeviceList(Snapshot);
        Assert.Equal(["main", "extra 2", "extra 1"], devices.Route("main", ["extra 2", "extra 1"]));
    }

    [Theory]
    [InlineData("main", "main")]
    [InlineData("main", "EXTRA 1")]
    [InlineData("main", "unknown")]
    [InlineData("changed", "extra 1")]
    public void RejectsStaleOrUnsafeSelection(string primary, string id)
    {
        var devices = new DeviceList(Snapshot);
        Assert.Throws<InvalidOperationException>(() => devices.Route(primary, [id]));
    }

    [Fact]
    public void RejectsEmptyAndDuplicateTargets()
    {
        var devices = new DeviceList(Snapshot);
        Assert.Throws<InvalidOperationException>(() => devices.Route("main", []));
        Assert.Throws<InvalidOperationException>(() => devices.Route("main", ["extra 1", "extra 1"]));
    }

    [Fact]
    public void RequiresExactlyOneDefault()
    {
        Assert.Throws<InvalidOperationException>(() => new DeviceList("[]"));
        Assert.Throws<InvalidOperationException>(() => new DeviceList(Snapshot.Replace("false", "true", StringComparison.Ordinal)));
        Assert.Throws<InvalidDataException>(() => new DeviceList(Snapshot.Replace("extra 2", "extra 1", StringComparison.Ordinal)));
    }
}
