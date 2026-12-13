using System.Text.Json;
using System.Text.Json.Nodes;
using Diabolical.Models;
using Diabolical.Services;
using Diabolical.Services.Mcp;
using Diabolical.Views;
using ModelContextProtocol;

namespace Diabolical.Tests;

public class GearTargetPriorityTests : IDisposable
{
    private readonly string _root;
    private readonly string _dataDirectory;
    private readonly string _targetsDirectory;
    private readonly ItemDatabaseService _database;
    private readonly GearTargetService _targets;
    private readonly DiabolicalMcpTools _sut;

    public GearTargetPriorityTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "DiabolicalPriorityTests_" + Guid.NewGuid());
        _dataDirectory = Path.Combine(_root, "characters");
        _targetsDirectory = Path.Combine(_root, "targets");
        Directory.CreateDirectory(_dataDirectory);
        Directory.CreateDirectory(_targetsDirectory);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "sample_character.json"),
            Path.Combine(_dataDirectory, "MyBarb.json"));
        _database = new ItemDatabaseService(_dataDirectory);
        _targets = new GearTargetService(_targetsDirectory, _database);
        _sut = new DiabolicalMcpTools(_database, _targets, new McpActivityLog(_ => { }));
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private Task<string> SetAsync(string slot, string name, int? priority = null, int? index = null, string? reason = null) =>
        _sut.SetSlotTarget("MyBarb", slot, new GearTargetInput
        {
            Base = new GearTargetBaseInput { Rarity = "Unique", UniqueName = name },
            Priority = priority,
            PriorityReason = reason,
        }, index);

    /// <summary>Target names in rank order, after checking that the saved ranks are exactly 1..n.</summary>
    private async Task<string> RankingAsync()
    {
        var ranked = (await _targets.LoadAsync("MyBarb")).Targets.Values.SelectMany(list => list).OrderBy(t => t.Priority).ToList();
        Assert.Equal(Enumerable.Range(1, ranked.Count), ranked.Select(t => t.Priority));
        return string.Join(" ", ranked.Select(t => t.Base.UniqueName));
    }

    private async Task SetUpThreeAsync()
    {
        await SetAsync("helm", "A");
        await SetAsync("boots", "B");
        await SetAsync("ring", "C");
    }

    [Theory]
    [InlineData(null, "A B C New")]
    [InlineData(1, "New A B C")]
    [InlineData(2, "A New B C")]
    [InlineData(99, "A B C New")]
    public async Task Set_NewTarget_TakesItsRankAndShiftsTheRest(int? priority, string expected)
    {
        await SetUpThreeAsync();

        await SetAsync("amulet", "New", priority);

        Assert.Equal(expected, await RankingAsync());
    }

    [Theory]
    [InlineData(null, "A New C")]
    [InlineData(1, "New A C")]
    [InlineData(3, "A C New")]
    [InlineData(99, "A C New")]
    public async Task Set_Replacement_KeepsRankUnlessGivenOne(int? priority, string expected)
    {
        await SetUpThreeAsync();

        await SetAsync("boots", "New", priority);

        Assert.Equal(expected, await RankingAsync());
    }

    [Fact]
    public async Task Clear_ClosesGaps()
    {
        await SetAsync("ring", "A");
        await SetAsync("helm", "B");
        await SetAsync("ring", "C");
        await SetAsync("boots", "D");

        await _sut.ClearSlotTarget("MyBarb", "helm");
        Assert.Equal("A C D", await RankingAsync());

        var node = JsonNode.Parse(await _sut.ClearSlotTarget("MyBarb", "ring"))!;
        Assert.Equal("D", await RankingAsync());
        Assert.Empty(node["targets"]!.AsArray());
        Assert.Equal("boots", Assert.Single(node["ranking"]!.AsArray())!["slot"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("ring", 1, "C A B")]
    [InlineData("helm", 2, "B A C")]
    [InlineData("helm", 99, "B C A")]
    [InlineData("boots", 2, "A B C")]
    public async Task SetTargetPriority_MovesOneTarget(string slot, int priority, string expected)
    {
        await SetUpThreeAsync();

        await _sut.SetTargetPriority("mybarb", slot, priority);

        Assert.Equal(expected, await RankingAsync());
    }

    [Fact]
    public async Task SetTargetPriority_ReasonIsKeptWhenOmitted()
    {
        await SetAsync("helm", "A", reason: "first reason");
        async Task<string> ReasonAsync() => (await _targets.LoadAsync("MyBarb")).Targets["helm"][0].PriorityReason;

        await _sut.SetTargetPriority("MyBarb", "helm", 1);
        Assert.Equal("first reason", await ReasonAsync());

        await _sut.SetTargetPriority("MyBarb", "helm", 1, priorityReason: "new reason");
        Assert.Equal("new reason", await ReasonAsync());

        await _sut.SetTargetPriority("MyBarb", "helm", 1, priorityReason: "");
        Assert.Equal("", await ReasonAsync());
    }

    [Fact]
    public async Task MultiItemCategory_RanksAreIndependentOfPosition()
    {
        await SetAsync("ring", "A");
        await SetAsync("helm", "B");
        await SetAsync("ring", "C");

        var missingIndex = await Assert.ThrowsAsync<McpException>(() => _sut.SetTargetPriority("MyBarb", "ring", 1));
        Assert.Contains("index", missingIndex.Message);

        var node = JsonNode.Parse(await _sut.SetTargetPriority("MyBarb", "ring", 1, index: 1))!;

        Assert.Equal("C A B", await RankingAsync());
        Assert.Equal(["A", "C"], node["targets"]!.AsArray().Select(t => t!["base"]!["uniqueName"]!.GetValue<string>()));
        Assert.Equal(["1 ring 1 C", "2 ring 0 A", "3 helm 0 B"],
            node["ranking"]!.AsArray().Select(r => $"{r!["priority"]} {r["slot"]} {r["index"]} {r["item"]}"));
    }

    [Fact]
    public async Task BadPriority_IsErrorAndChangesNothing()
    {
        await SetUpThreeAsync();

        foreach (var call in new Func<Task>[]
                 {
                     () => SetAsync("amulet", "New", 0),
                     () => SetAsync("amulet", "New", -1),
                     () => _sut.SetTargetPriority("MyBarb", "helm", 0),
                 })
        {
            Assert.Contains("whole number from 1", (await Assert.ThrowsAsync<McpException>(call)).Message);
        }

        await Assert.ThrowsAsync<McpException>(() => _sut.SetTargetPriority("MyBarb", "gloves", 1));
        await Assert.ThrowsAsync<McpException>(() => _sut.SetTargetPriority("MyBarb", "ring", 1, index: 1));
        Assert.Equal("A B C", await RankingAsync());
    }

    [Fact]
    public void WrongTypePriority_ErrorSaysWhatIsAllowed()
    {
        var ex = Assert.ThrowsAny<JsonException>(() => JsonSerializer.Deserialize<GearTargetInput>("""{ "priority": "high" }"""));

        Assert.Contains("priority must be a whole number from 1", DiabolicalMcpTools.DescribeArgumentError(ex));
    }

    [Fact]
    public async Task LegacyFile_LoadsRankedInFileOrderWithoutBeingRewritten()
    {
        const string legacy = """
            { "character": "MyBarb", "lastUpdated": "2026-12-13T00:00:00Z", "targets": {
              "boots": [ { "base": { "rarity": "Unique", "uniqueName": "A" } } ],
              "ring": [ { "base": { "rarity": "Unique", "uniqueName": "B" } },
                        { "base": { "rarity": "Unique", "uniqueName": "C" }, "priority": 4 } ],
              "helm": [ { "base": { "rarity": "Unique", "uniqueName": "D" } } ] } }
            """;
        var path = Path.Combine(_targetsDirectory, "MyBarb.json");
        File.WriteAllText(path, legacy);

        Assert.Equal("C A B D", await RankingAsync());
        await _sut.GetTargets("MyBarb");
        await _sut.GetEquipment("MyBarb");
        Assert.Equal(legacy, File.ReadAllText(path));

        await SetAsync("seal", "E");

        Assert.Equal("C A B D E", await RankingAsync());
        var saved = JsonNode.Parse(File.ReadAllText(path))!["targets"]!;
        Assert.Equal(2, saved["boots"]![0]!["priority"]!.GetValue<int>());
    }

    [Fact]
    public async Task ReadsAndExport_OrderCategoriesByBestRank()
    {
        var equipmentPath = Path.Combine(_dataDirectory, "MyBarb.json");
        var before = File.ReadAllBytes(equipmentPath);
        await SetUpThreeAsync();
        await SetAsync("ring", "D");
        await _sut.SetTargetPriority("MyBarb", "ring", 1, index: 1);

        var targets = JsonNode.Parse(await _sut.GetTargets("MyBarb"))!["targets"]!.AsObject();
        var equipment = await _sut.GetEquipment("MyBarb");
        var export = await _targets.SerializeWithTargetsAsync("MyBarb", await _database.LoadAsync("MyBarb"));

        Assert.Equal(["ring", "helm", "boots"], targets.Select(entry => entry.Key));
        Assert.Equal(["ring", "helm", "boots"], JsonNode.Parse(equipment)!["targets"]!.AsObject().Select(entry => entry.Key));
        Assert.Equal(equipment, export);
        Assert.Equal(before, File.ReadAllBytes(equipmentPath));
    }

    [Fact]
    public async Task Changed_FiresWithTheSavedNameAfterEachWriteOnly()
    {
        var changes = new List<string>();
        _targets.Changed += changes.Add;

        await _sut.GetTargets("mybarb");
        await Assert.ThrowsAsync<McpException>(() => _sut.ClearSlotTarget("mybarb", "helm"));
        Assert.Empty(changes);

        await _sut.SetSlotTarget("mybarb", "helm", new GearTargetInput { Base = new GearTargetBaseInput { Rarity = "Any" } });
        await _sut.SetTargetPriority("mybarb", "helm", 1);
        await _sut.ClearSlotTarget("mybarb", "helm");
        Assert.Equal(["MyBarb", "MyBarb", "MyBarb"], changes);
    }

    [Fact]
    public async Task EquipmentRows_ShowBestRankOfTheirCategory()
    {
        await SetAsync("helm", "A");
        await SetAsync("ring", "B", reason: "Example reason");
        await SetAsync("ring", "C");
        var character = new CharacterEquipment
        {
            Equipment =
            {
                ["Ring"] = [new EquipmentItem { Name = "Ring 1" }, new EquipmentItem { Name = "Ring 2" }],
                ["boots"] = [new EquipmentItem { Name = "Boots" }],
            },
        };

        var rows = EquipmentRow.Build(character, await _targets.LoadAsync("MyBarb"));

        Assert.Equal([null, 2, 2], rows.Select(row => row.Priority));
        Assert.Null(rows[0].PriorityToolTip);
        Assert.Contains("Example reason", rows[1].PriorityToolTip);
    }
}
