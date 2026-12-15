using System.Text.Json;
using AgingTool.Shared.Infrastructure;

namespace AgingTool.Tests.Unit;

public class JsonOptionsTests
{
    [Fact]
    public void Default_writes_indented_pascal_case_and_reads_case_insensitively_with_comments()
    {
        var json = JsonSerializer.Serialize(new Station("线体-1"), JsonOptions.Default);

        Assert.Contains("LineStation", json, StringComparison.Ordinal);
        Assert.Contains("\n", json, StringComparison.Ordinal);

        var differentCase = JsonSerializer.Deserialize<Station>("""{ "linestation": "A1" }""", JsonOptions.Default);
        var commented = JsonSerializer.Deserialize<Station>("""{ /* note */ "LineStation": "B2" }""", JsonOptions.Default);

        Assert.Equal("A1", differentCase!.LineStation);
        Assert.Equal("B2", commented!.LineStation);
    }

    private sealed record Station(string LineStation);
}
