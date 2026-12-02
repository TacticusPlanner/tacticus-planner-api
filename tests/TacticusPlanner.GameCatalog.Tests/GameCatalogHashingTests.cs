using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using TacticusPlanner.GameCatalog.Utils;
using Xunit;

namespace TacticusPlanner.GameCatalog.Tests;

public sealed class GameCatalogHashingTests
{
    [Fact]
    public void CanonicalJsonHashIgnoresFormattingAndKeyOrderButChangesWithContent()
    {
        using var original = JsonDocument.Parse("""{"b":2,"a":["x","y"]}""");
        using var reformatted = JsonDocument.Parse("""
            {
              "a": [
                "x",
                "y"
              ],
              "b": 2
            }
            """);
        using var changed = JsonDocument.Parse("""{"b":3,"a":["x","y"]}""");

        var originalHash = GameCatalogHashing.ComputeCanonicalJsonHash(original.RootElement);

        // Whitespace and object key order do not affect the hash; a changed value does.
        Assert.Equal(originalHash, GameCatalogHashing.ComputeCanonicalJsonHash(reformatted.RootElement));
        Assert.NotEqual(originalHash, GameCatalogHashing.ComputeCanonicalJsonHash(changed.RootElement));
    }

    [Fact]
    public void CanonicalJsonHashIsArrayOrderSensitive()
    {
        using var first = JsonDocument.Parse("""["x","y"]""");
        using var reordered = JsonDocument.Parse("""["y","x"]""");

        // Arrays are ordered data, so reordering elements must change the hash.
        Assert.NotEqual(
            GameCatalogHashing.ComputeCanonicalJsonHash(first.RootElement),
            GameCatalogHashing.ComputeCanonicalJsonHash(reordered.RootElement));
    }

    [Fact]
    public void SnapshotHashChangesWhenAnyDatasetHashChanges()
    {
        var baseHashes = new Dictionary<string, string> { ["characters"] = "h1", ["mows"] = "h2" };
        var changedHashes = new Dictionary<string, string> { ["characters"] = "h1", ["mows"] = "h2-changed" };

        var baseHash = GameCatalogHashing.ComputeSnapshotHash("dev-1", "s1", "1.40", baseHashes);

        Assert.Equal(baseHash, GameCatalogHashing.ComputeSnapshotHash("dev-1", "s1", "1.40", baseHashes));
        Assert.NotEqual(baseHash, GameCatalogHashing.ComputeSnapshotHash("dev-1", "s1", "1.40", changedHashes));
        Assert.NotEqual(baseHash, GameCatalogHashing.ComputeSnapshotHash("dev-2", "s1", "1.40", baseHashes));
        Assert.NotEqual(baseHash, GameCatalogHashing.ComputeSnapshotHash("dev-1", "s2", "1.40", baseHashes));
    }

    [Theory]
    [InlineData("""{"b":1,"a":2,"B":3,"_":4,"aa":5,"a1":6}""")]
    [InlineData("""{"é":1,"z":2,"\u0041":3,"A":4,"€":5,"😀":6,"\uFF21":7}""")]
    [InlineData("""{"k\"q":1,"k":2,"k\\":3,"<":4,"\u003c":5}""")]
    [InlineData("""{"dup":1,"x":0,"dup":2}""")]
    [InlineData("""{"o":{"y":[{"b":1,"a":{}},[],{}],"x":"\u00e9\n"},"n":-1.50e3,"t":true,"f":false,"z":null}""")]
    [InlineData("""[{"b":1,"a":2},{"a":3}]""")]
    [InlineData("\"plain\"")]
    public void CanonicalJsonHashMatchesAStableOrdinalSortByName(string json)
    {
        using var document = JsonDocument.Parse(json);

        Assert.Equal(ReferenceHash(document.RootElement), GameCatalogHashing.ComputeCanonicalJsonHash(document.RootElement));
    }

    [Fact]
    public void CanonicalJsonHashOfAValueMatchesHashingItsSerializedElement()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var value = new HashingProbe(
            "Zoë <b>",
            [3, 1, 2],
            new Dictionary<string, int> { ["zeta"] = 1, ["Alpha"] = 2, ["émile"] = 3, ["a+b"] = 4 },
            [new HashingProbe("nested", [], new Dictionary<string, int>(), [])]);
        var large = Enumerable.Range(0, 2_000).Select(index => value with { Name = $"unit-{index}" }).ToList();

        Assert.Equal(
            ReferenceHash(JsonSerializer.SerializeToElement(value, options)),
            GameCatalogHashing.ComputeCanonicalJsonHash(value, options));
        Assert.Equal(
            ReferenceHash(JsonSerializer.SerializeToElement(large, options)),
            GameCatalogHashing.ComputeCanonicalJsonHash(large, options));
    }

    private sealed record HashingProbe(
        string Name,
        int[] Values,
        Dictionary<string, int> ByKey,
        [property: JsonPropertyName("Children")] List<HashingProbe> Children);

    /// <summary>The original implementation: a stable LINQ ordinal sort of every object's properties by name.</summary>
    private static string ReferenceHash(JsonElement element)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            WriteReference(writer, element);
        }

        return Convert.ToHexString(SHA256.HashData(stream.ToArray())).ToLowerInvariant();
    }

    private static void WriteReference(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in element.EnumerateObject().OrderBy(property => property.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Name);
                    WriteReference(writer, property.Value);
                }

                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                {
                    WriteReference(writer, item);
                }

                writer.WriteEndArray();
                break;
            default:
                element.WriteTo(writer);
                break;
        }
    }
}
