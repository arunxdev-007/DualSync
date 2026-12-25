using DualSync.Infrastructure;
using Microsoft.Extensions.Logging;

namespace DualSync.Infrastructure.Tests;

public sealed class JsonLinesFileLoggerProviderTests
{
    [Fact]
    public void WritesStructuredRecordsFromItsBoundedBackgroundQueue()
    {
        var directory = Path.Combine(Path.GetTempPath(), "DualSync.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            using var provider = new JsonLinesFileLoggerProvider(directory);
            var logger = provider.CreateLogger("DualSync.Tests.Logger");
            KeyValuePair<string, object?>[] state =
            [
                new("EndpointId", "speaker-one"),
                new("{OriginalFormat}", "Selected endpoint {EndpointId}")
            ];
            logger.Log(
                LogLevel.Information,
                new EventId(1),
                state,
                null,
                static (items, _) => $"Selected endpoint {items[0].Value}");
            Assert.EndsWith("Selected endpoint speaker-one", Assert.Single(provider.RecentEntries), StringComparison.Ordinal);

            provider.Dispose();

            var logFile = Assert.Single(Directory.GetFiles(directory, "*.jsonl"));
            var record = File.ReadAllText(logFile);
            Assert.Contains("\"EndpointId\":\"speaker-one\"", record);
            Assert.Contains("\"Message\":\"Selected endpoint speaker-one\"", record);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
