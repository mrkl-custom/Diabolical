using System.Text.Json;
using System.Text.Json.Nodes;
using Diabolical.Models;
using Diabolical.Services;
using Diabolical.Services.Mcp;
using ModelContextProtocol;

namespace Diabolical.Tests;

public class GearTargetMcpToolsTests : IDisposable
{
    private readonly string _root;
    private readonly string _dataDirectory;
    private readonly string _targetsDirectory;
    private readonly ItemDatabaseService _database;
    private readonly GearTargetService _targets;
    private readonly List<string> _log = new();
    private readonly DiabolicalMcpTools _sut;

    public GearTargetMcpToolsTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "DiabolicalTargetTests_" + Guid.NewGuid());
        _dataDirectory = Path.Combine(_root, "characters");
        _targetsDirectory = Path.Combine(_root, "targets");
        Directory.CreateDirectory(_dataDirectory);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "sample_character.json"),
            Path.Combine(_dataDirectory, "MyBarb.json"));
        _database = new ItemDatabaseService(_dataDirectory);
        _targets = new GearTargetService(_targetsDirectory, _database);
        _sut = new DiabolicalMcpTools(_database, _targets, new McpActivityLog(message =>
        {
            lock (_log)
            {
                _log.Add(message);
            }
        }));
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static GearTargetInput Target(string uniqueName) => new()
    {
        Base = new GearTargetBaseInput { Rarity = "Unique", UniqueName = uniqueName },
        Affixes = [new GearTargetAffixInput { Text = "Maximum Life", GreaterAffix = true }],
    };

    private static List<string> Names(string json) =>
        JsonNode.Parse(json)!["targets"]!.AsArray().Select(t => t!["base"]!["uniqueName"]!.GetValue<string>()).ToList();

    [Fact]
    public async Task GetEquipment_WithAndWithoutTargets_MatchesExport()
    {
        // The same calls MainWindow's Export makes.
        async Task<string> ExportAsync() =>
            await _targets.SerializeWithTargetsAsync("MyBarb", await _database.LoadAsync("MyBarb"));

        var without = await _sut.GetEquipment("mybarb");
        Assert.Equal(await ExportAsync(), without);
        Assert.Empty(JsonNode.Parse(without)!["targets"]!.AsObject());

        await _sut.SetSlotTarget("MyBarb", "helm", Target("Example Helm"));

        var with = await _sut.GetEquipment("mybarb");
        Assert.Equal(await ExportAsync(), with);
        var node = JsonNode.Parse(with)!.AsObject();
        Assert.Equal(["character", "class", "lastUpdated", "equipment", "targets"], node.Select(p => p.Key));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(await _sut.GetTargets("MyBarb"))!["targets"], node["targets"]));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(without)!["equipment"], node["equipment"]));
    }

    [Fact]
    public async Task SetGetClear_RoundTripsWithoutTouchingEquipmentFile()
    {
        var equipmentPath = Path.Combine(_dataDirectory, "MyBarb.json");
        var before = File.ReadAllBytes(equipmentPath);
        var input = JsonSerializer.Deserialize<GearTargetInput>("""
            { "base": { "rarity": "mythic", "uniqueName": "Example Idol", "itemType": "Amulet", "ancestral": true },
              "affixes": [ { "text": "Dexterity", "greaterAffix": true }, { "text": "Attack Speed" } ],
              "tempers": ["Damage Over Time"], "masterwork": "Max rank (25)", "power": null,
              "source": "Example source", "notes": "Example notes", "updatedAt": "2001-01-01T00:00:00Z" }
            """)!;

        await _sut.SetSlotTarget("mybarb", "Amulet", input);

        var file = JsonNode.Parse(await _sut.GetTargets("MyBarb"))!;
        Assert.Equal("MyBarb", file["character"]!.GetValue<string>());
        Assert.False(file.AsObject().ContainsKey("example"));
        var saved = file["targets"]!["amulet"]![0]!.AsObject();
        Assert.True(saved["updatedAt"]!.GetValue<DateTime>() > DateTime.UtcNow.AddMinutes(-5));
        saved.Remove("updatedAt");
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""
            { "base": { "rarity": "Mythic", "uniqueName": "Example Idol", "itemType": "Amulet", "ancestral": true },
              "affixes": [ { "text": "Dexterity", "greaterAffix": true }, { "text": "Attack Speed", "greaterAffix": false } ],
              "tempers": ["Damage Over Time"], "masterwork": "Max rank (25)", "power": "",
              "source": "Example source", "notes": "Example notes", "priority": 1, "priorityReason": "" }
            """), saved));

        await _sut.ClearSlotTarget("MyBarb", "amulet");

        Assert.True(JsonNode.Parse(await _sut.GetTargets("MyBarb"))!.AsObject().ContainsKey("example"));
        Assert.Equal(before, File.ReadAllBytes(equipmentPath));
        Assert.Equal(["MyBarb.json"], Directory.GetFiles(_dataDirectory).Select(Path.GetFileName));
        Assert.Equal(["MyBarb.json"], Directory.GetFiles(_targetsDirectory).Select(Path.GetFileName));
        Assert.Contains("MCP: set_slot_target(mybarb, Amulet)", _log);
        Assert.Contains("MCP: clear_slot_target(MyBarb, amulet)", _log);
    }

    [Fact]
    public async Task GetTargets_None_ReturnsExampleThatSetAccepts()
    {
        var node = JsonNode.Parse(await _sut.GetTargets("MyBarb"))!;

        Assert.Empty(node["targets"]!.AsObject());
        Assert.False(Directory.Exists(_targetsDirectory));
        var example = node["example"]!;
        await _sut.SetSlotTarget("MyBarb", example["slot"]!.GetValue<string>(),
            example["target"].Deserialize<GearTargetInput>()!);
    }

    [Fact]
    public async Task Set_SingleItemCategory_Replaces()
    {
        await _sut.SetSlotTarget("MyBarb", "helm", Target("A"));

        Assert.Equal(["B"], Names(await _sut.SetSlotTarget("MyBarb", "helm", Target("B"))));
        Assert.Equal(["C"], Names(await _sut.SetSlotTarget("MyBarb", "helm", Target("C"), 0)));
    }

    [Fact]
    public async Task Set_MultiItemCategory_AppendsThenAsksForIndexWhenFull()
    {
        await _sut.SetSlotTarget("MyBarb", "ring", Target("A"));
        Assert.Equal(["A", "B"], Names(await _sut.SetSlotTarget("MyBarb", "ring", Target("B"))));

        var ex = await Assert.ThrowsAsync<McpException>(() => _sut.SetSlotTarget("MyBarb", "ring", Target("C")));
        Assert.Contains("index", ex.Message);

        Assert.Equal(["C", "B"], Names(await _sut.SetSlotTarget("MyBarb", "ring", Target("C"), 0)));
        Assert.Equal(["B"], Names(await _sut.ClearSlotTarget("MyBarb", "ring", 0)));
    }

    [Theory]
    [InlineData("helm", 1, "up to 1")]
    [InlineData("charm", 6, "up to 6")]
    [InlineData("charm", -1, "up to 6")]
    [InlineData("charm", 2, "gap")]
    public async Task Set_BadIndex_IsError(string slot, int index, string expected)
    {
        var ex = await Assert.ThrowsAsync<McpException>(() => _sut.SetSlotTarget("MyBarb", slot, Target("A"), index));

        Assert.Contains(expected, ex.Message);
    }

    [Fact]
    public async Task Clear_NothingThere_IsErrorAndKeepsTheRest()
    {
        await Assert.ThrowsAsync<McpException>(() => _sut.ClearSlotTarget("MyBarb", "helm"));

        await _sut.SetSlotTarget("MyBarb", "ring", Target("A"));
        await Assert.ThrowsAsync<McpException>(() => _sut.ClearSlotTarget("MyBarb", "ring", 1));

        Assert.Single((await _targets.LoadAsync("MyBarb")).Targets["ring"]);
    }

    [Fact]
    public async Task BadSlot_ListsCategories()
    {
        var set = await Assert.ThrowsAsync<McpException>(() => _sut.SetSlotTarget("MyBarb", "hat", Target("A")));
        var clear = await Assert.ThrowsAsync<McpException>(() => _sut.ClearSlotTarget("MyBarb", "hat"));

        Assert.All(ItemDatabaseService.Categories, c =>
        {
            Assert.Contains(c, set.Message);
            Assert.Contains(c, clear.Message);
        });
    }

    [Theory]
    [InlineData("""{ "base": { "rarity": "Rare" } }""", "Any, Legendary, Unique, Mythic")]
    [InlineData("""{ "base": { "itemType": "Helm" } }""", "Any, Legendary, Unique, Mythic")]
    [InlineData("""{ "notes": "x" }""", "target.base is required")]
    [InlineData("""{ "base": { "rarity": "Any" }, "sockets": [] }""", "target: sockets")]
    [InlineData("""{ "base": { "rarity": "Any", "name": "x" } }""", "target.base: name")]
    [InlineData("""{ "base": { "rarity": "Any" }, "affixes": [ { "text": "x", "ga": true } ] }""", "target.affixes: ga")]
    [InlineData("""{ "base": { "rarity": "Any" }, "affixes": [ null ] }""", "needs a text")]
    public async Task Set_BadFrame_IsErrorAndWritesNothing(string target, string expected)
    {
        var ex = await Assert.ThrowsAsync<McpException>(() =>
            _sut.SetSlotTarget("MyBarb", "helm", JsonSerializer.Deserialize<GearTargetInput>(target)!));

        Assert.Contains(expected, ex.Message);
        Assert.False(Directory.Exists(_targetsDirectory));
    }

    [Fact]
    public async Task Set_RunawayText_IsError()
    {
        var target = Target("A");
        target.Notes = new string('x', 100_000);

        await Assert.ThrowsAsync<McpException>(() => _sut.SetSlotTarget("MyBarb", "helm", target));
    }

    [Theory]
    [InlineData("Nobody")]
    [InlineData(@"..\characters\MyBarb")]
    public async Task UnknownCharacter_ListsKnownOnesAndWritesNothing(string name)
    {
        foreach (var call in new Func<Task>[]
                 {
                     () => _sut.GetTargets(name),
                     () => _sut.SetSlotTarget(name, "helm", Target("A")),
                     () => _sut.ClearSlotTarget(name, "helm"),
                 })
        {
            var ex = await Assert.ThrowsAsync<McpException>(call);
            Assert.Contains("Known characters: MyBarb", ex.Message);
        }

        Assert.False(Directory.Exists(_targetsDirectory));
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("null")]
    [InlineData("""{ "targets": null }""")]
    [InlineData("""{ "targets": { "helm": null } }""")]
    [InlineData("""{ "targets": { "helm": [ null ] } }""")]
    [InlineData("""{ "targets": { "helm": [ { "base": null } ] } }""")]
    public async Task CorruptedTargetsFile_IsErrorEverywhereAndLeftAlone(string content)
    {
        Directory.CreateDirectory(_targetsDirectory);
        var path = Path.Combine(_targetsDirectory, "MyBarb.json");
        File.WriteAllText(path, content);

        foreach (var call in new Func<Task>[]
                 {
                     () => _sut.GetTargets("MyBarb"),
                     () => _sut.GetEquipment("MyBarb"),
                     () => _sut.SetSlotTarget("MyBarb", "helm", Target("A")),
                     () => _sut.ClearSlotTarget("MyBarb", "helm"),
                 })
        {
            var ex = await Assert.ThrowsAsync<McpException>(call);
            Assert.Contains("corrupted", ex.Message);
        }

        Assert.Equal(content, File.ReadAllText(path));
    }

    [Fact]
    public async Task ConcurrentWritesAndReads_LoseNothing()
    {
        var ui = new GearTargetService(_targetsDirectory, _database);

        await Task.WhenAll(ItemDatabaseService.Categories.SelectMany(slot => new Task[]
        {
            Task.Run(() => _sut.SetSlotTarget("MyBarb", slot, Target(slot))),
            Task.Run(() => ui.LoadAsync("MyBarb")),
        }));

        Assert.Equal(ItemDatabaseService.Categories.Count, (await ui.LoadAsync("MyBarb")).Targets.Count);
    }

    [Fact]
    public void Formatter_ShowsTheWholeTarget()
    {
        var updated = new DateTime(2026, 12, 13, 12, 0, 0, DateTimeKind.Utc);
        var date = updated.ToLocalTime().ToString("yyyy-MM-dd");
        var target = new GearTarget
        {
            Base = new GearTargetBase { Rarity = "Mythic", UniqueName = "Example Idol", ItemType = "Amulet", Ancestral = true },
            Affixes = [new ItemAffix { Text = "Dexterity", GreaterAffix = true }, new ItemAffix { Text = "Attack Speed" }],
            Tempers = ["Damage Over Time"],
            Priority = 2,
            PriorityReason = "Example reason",
            UpdatedAt = updated,
        };

        Assert.Equal(
            "Example Idol - Ancestral Mythic Amulet\n  GA  Dexterity\n  -  Attack Speed\nTemper: Damage Over Time\n" +
            $"Updated {date}",
            GearTargetFormatter.Format(target).ReplaceLineEndings("\n"));
        Assert.Equal("#2 Example Idol - Ancestral Mythic Amulet\nExample reason",
            GearTargetFormatter.FormatSummary(target).ReplaceLineEndings("\n"));
        Assert.Equal("#1 Any item", GearTargetFormatter.FormatSummary(
            new GearTarget { Base = new GearTargetBase { Rarity = "Any" }, Priority = 1 }));
    }
}
