using System.Text.Json;
using System.Text.Json.Nodes;
using Diabolical.Models;
using Diabolical.Services;
using Diabolical.Services.Mcp;
using ModelContextProtocol;

namespace Diabolical.Tests;

public class DiabolicalMcpToolsTests : IDisposable
{
    private readonly string _dataDirectory;
    private readonly ItemDatabaseService _database;
    private readonly List<string> _log = new();
    private readonly DiabolicalMcpTools _sut;

    public DiabolicalMcpToolsTests()
    {
        _dataDirectory = Path.Combine(Path.GetTempPath(), "DiabolicalMcpTests_" + Guid.NewGuid());
        Directory.CreateDirectory(_dataDirectory);
        _database = new ItemDatabaseService(_dataDirectory);
        _sut = new DiabolicalMcpTools(_database, new McpActivityLog(_log.Add));
    }

    public void Dispose()
    {
        if (Directory.Exists(_dataDirectory))
        {
            Directory.Delete(_dataDirectory, recursive: true);
        }
    }

    private void CopyFixture(string asName) =>
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "sample_character.json"),
            Path.Combine(_dataDirectory, asName + ".json"));

    [Fact]
    public async Task ListCharacters_ReturnsNameClassAndLastUpdated()
    {
        CopyFixture("MyBarb");
        await _database.UpsertItemAsync("Sorc", "helm", new EquipmentItem { Name = "Hat" }, "Sorcerer");

        using var doc = JsonDocument.Parse(await _sut.ListCharacters());

        var entries = doc.RootElement.EnumerateArray().ToList();
        Assert.Equal(2, entries.Count);
        Assert.Equal("MyBarb", entries[0].GetProperty("character").GetString());
        Assert.Equal("Barbarian", entries[0].GetProperty("class").GetString());
        Assert.Equal(new DateTime(2026, 7, 6, 0, 0, 0, DateTimeKind.Utc), entries[0].GetProperty("lastUpdated").GetDateTime().ToUniversalTime());
        Assert.Equal("Sorcerer", entries[1].GetProperty("class").GetString());
        Assert.Contains("MCP: list_characters", _log);
    }

    [Fact]
    public async Task ListCharacters_CorruptedFile_ListedWithErrorInsteadOfFailing()
    {
        CopyFixture("MyBarb");
        File.WriteAllText(Path.Combine(_dataDirectory, "Broken.json"), "{ not json");

        using var doc = JsonDocument.Parse(await _sut.ListCharacters());

        var broken = doc.RootElement.EnumerateArray().Single(e => e.GetProperty("character").GetString() == "Broken");
        Assert.True(broken.TryGetProperty("error", out _));
    }

    [Fact]
    public async Task GetEquipment_MatchesExportJson()
    {
        CopyFixture("MyBarb");
        var expected = ItemDatabaseService.Serialize((await _database.LoadExistingAsync("MyBarb"))!);

        var json = await _sut.GetEquipment("mybarb");

        Assert.Equal(expected, json);
    }

    [Fact]
    public async Task GetEquipment_UnknownCharacter_ListsKnownOnesAndCreatesNothing()
    {
        CopyFixture("MyBarb");

        var ex = await Assert.ThrowsAsync<McpException>(() => _sut.GetEquipment("Nobody"));

        Assert.Contains("Nobody", ex.Message);
        Assert.Contains("MyBarb", ex.Message);
        Assert.False(File.Exists(Path.Combine(_dataDirectory, "Nobody.json")));
    }

    [Fact]
    public async Task GetEquipment_PathTraversalName_IsUnknownCharacter()
    {
        CopyFixture("MyBarb");

        await Assert.ThrowsAsync<McpException>(() => _sut.GetEquipment(@"..\MyBarb"));
    }

    [Fact]
    public async Task GetEquipment_CorruptedFile_IsError()
    {
        File.WriteAllText(Path.Combine(_dataDirectory, "Broken.json"), "{ not json");

        var ex = await Assert.ThrowsAsync<McpException>(() => _sut.GetEquipment("Broken"));

        Assert.Contains("corrupted", ex.Message);
        Assert.Equal("{ not json", File.ReadAllText(Path.Combine(_dataDirectory, "Broken.json")));
    }

    [Fact]
    public async Task GetSlot_SingleItem_UsesSlotInlinedShape()
    {
        CopyFixture("MyBarb");
        var helm = (await _database.LoadExistingAsync("MyBarb"))!.Equipment["helm"][0];

        using var doc = JsonDocument.Parse(await _sut.GetSlot("MyBarb", "Helm"));

        var item = Assert.Single(doc.RootElement.EnumerateArray());
        Assert.Equal("slot", item.EnumerateObject().First().Name);
        Assert.Equal("helm", item.GetProperty("slot").GetString());
        Assert.True(JsonNode.DeepEquals(
            JsonNode.Parse(ItemDatabaseService.SerializeItem("helm", helm)),
            JsonNode.Parse(item.GetRawText())));
    }

    [Fact]
    public async Task GetSlot_MultiItemCategory_ReturnsAllItems()
    {
        await _database.UpsertItemAsync("Rogue", "ring", new EquipmentItem { Name = "Ring A" });
        await _database.UpsertItemAsync("Rogue", "ring", new EquipmentItem { Name = "Ring B" });

        using var doc = JsonDocument.Parse(await _sut.GetSlot("Rogue", "ring"));

        var names = doc.RootElement.EnumerateArray().Select(e => e.GetProperty("name").GetString()).ToList();
        Assert.Equal(["Ring A", "Ring B"], names);
    }

    [Fact]
    public async Task GetSlot_UnknownOrEmptySlot_ListsSlotsWithItems()
    {
        CopyFixture("MyBarb");

        var ex = await Assert.ThrowsAsync<McpException>(() => _sut.GetSlot("MyBarb", "boots"));

        Assert.Contains("helm", ex.Message);
        Assert.Contains("weapon", ex.Message);
    }

    [Fact]
    public async Task GetSlot_FileWithoutSeason16Fields_LoadsWithDefaults()
    {
        const string oldFile = """
            {
              "character": "Old",
              "class": "Druid",
              "lastUpdated": "2026-07-11T00:00:00Z",
              "equipment": {
                "Amulet": [ { "name": "Old Amulet", "rarity": "Legendary", "quality": "Normal", "itemPower": 750,
                              "affixes": [ { "text": "+10% Damage", "greaterAffix": false } ],
                              "specialEffects": [], "sockets": [], "transfigured": false, "modifiable": true } ]
              }
            }
            """;
        File.WriteAllText(Path.Combine(_dataDirectory, "Old.json"), oldFile);

        using var doc = JsonDocument.Parse(await _sut.GetSlot("Old", "amulet"));

        var item = Assert.Single(doc.RootElement.EnumerateArray());
        Assert.Equal("amulet", item.GetProperty("slot").GetString());
        Assert.False(item.GetProperty("horadric").GetBoolean());
        Assert.Equal("", item.GetProperty("talismanSet").GetString());
    }
}
