using System.Text.Json;
using System.Text.Json.Nodes;
using ChromeSwitch.Core.Persistence;
using Xunit;

namespace ChromeSwitch.Tests.Persistence;

public sealed class RawJsonNodeTests
{
    [Fact]
    public void 规则写入器原样保留现有项的重复属性()
    {
        const string content = """
            {"rules":[{"host":"a.example","host":"b.example","target":{"kind":"chromeProfile","id":"Default"}}]}
            """;
        using var document = JsonDocument.Parse(content);
        var item = document.RootElement.GetProperty("rules")[0].Clone();
        var writeDocument = new RuleWriteDocument(
            new JsonObject
            {
                ["schemaVersion"] = 1,
                ["rules"] = new JsonArray(),
            },
            [new RuleEntry(item, null)]);

        var bytes = writeDocument.ToUtf8Bytes();

        using var roundTrip = JsonDocument.Parse(bytes);
        var properties = roundTrip.RootElement.GetProperty("rules")[0]
            .EnumerateObject()
            .Where(property => property.Name == "host");
        Assert.Equal(2, properties.Count());
    }
}
