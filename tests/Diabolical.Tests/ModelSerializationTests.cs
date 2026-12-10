using System.Text.Json;
using System.Text.Json.Nodes;
using Diabolical.Models;

namespace Diabolical.Tests;

public class ModelSerializationTests
{
    private static readonly string FixturePath = Path.Combine(
        AppContext.BaseDirectory, "Fixtures", "sample_character.json");

    [Fact]
    public void Deserialize_PopulatesExpectedFields()
    {
        var json = File.ReadAllText(FixturePath);

        var character = JsonSerializer.Deserialize<CharacterEquipment>(json);

        Assert.NotNull(character);
        Assert.Equal("MyBarb", character!.Character);
        Assert.Equal("Barbarian", character.Class);
        Assert.Equal(new DateTime(2026, 7, 6, 0, 0, 0, DateTimeKind.Utc), character.LastUpdated.ToUniversalTime());

        Assert.True(character.Equipment.ContainsKey("helm"));
        var helm = Assert.Single(character.Equipment["helm"]);
        Assert.Equal("Rage of Harrogath", helm.Name);
        Assert.Equal("Helm", helm.ItemType);
        Assert.Equal(ItemRarity.Unique, helm.Rarity);
        Assert.Equal(ItemQuality.Ancestral, helm.Quality);
        Assert.Equal(800, helm.ItemPower);
        Assert.Equal(29, helm.MasterworkingQuality);
        Assert.Equal(2, helm.Affixes.Count);
        Assert.True(helm.Affixes[1].GreaterAffix);
        Assert.Single(helm.SpecialEffects);
        Assert.Empty(helm.Sockets);
        Assert.False(helm.Transfigured);
        Assert.True(helm.Modifiable);
        Assert.False(helm.Horadric);
        Assert.Equal(string.Empty, helm.TalismanSet);

        Assert.True(character.Equipment.ContainsKey("weapon"));
        var weapon = Assert.Single(character.Equipment["weapon"]);
        Assert.Equal(ItemRarity.Legendary, weapon.Rarity);
        Assert.Equal(ItemQuality.Normal, weapon.Quality);
        Assert.Equal(12, weapon.MasterworkingQuality);
        Assert.Equal("Aspect of Disobedience", Assert.Single(weapon.SpecialEffects));
        Assert.Equal("Empty Socket", Assert.Single(weapon.Sockets));

        Assert.True(character.Equipment.ContainsKey("ring"));
        var ring = Assert.Single(character.Equipment["ring"]);
        Assert.True(ring.Horadric);
        Assert.Equal("Example Covenant of Illustration", ring.TalismanSet);
        Assert.Equal("+1 Set Count to Example Covenant of Illustration", ring.Affixes[1].Text);
    }

    [Fact]
    public void Deserialize_CharacterFileWithoutHoradricOrTalismanSetFields_FallsBackToDefaults()
    {
        // A character file saved before Season 16 (horadric/talismanSet didn't exist yet)
        // must still load, with both fields defaulting to false/"".
        const string json = """
            {"name":"Old Helm","itemType":"Helm","rarity":"Rare","quality":"Normal","itemPower":500,
             "affixes":[],"specialEffects":[],"sockets":[],"transfigured":false,"modifiable":true}
            """;

        var item = JsonSerializer.Deserialize<EquipmentItem>(json);

        Assert.NotNull(item);
        Assert.False(item!.Horadric);
        Assert.Equal(string.Empty, item.TalismanSet);
    }

    [Fact]
    public void RoundTrip_HoradricItemWithTalismanSet_PreservesBothFields()
    {
        var item = new EquipmentItem
        {
            Name = "Example Band of Illustration",
            ItemType = "Ancestral Horadric Legendary Ring",
            Rarity = ItemRarity.Legendary,
            Quality = ItemQuality.Ancestral,
            Horadric = true,
            TalismanSet = "Example Covenant of Illustration"
        };

        var json = JsonSerializer.Serialize(item);
        var roundTripped = JsonSerializer.Deserialize<EquipmentItem>(json);

        Assert.NotNull(roundTripped);
        Assert.True(roundTripped!.Horadric);
        Assert.Equal("Example Covenant of Illustration", roundTripped.TalismanSet);
    }

    [Fact]
    public void RoundTrip_MatchesOriginalJsonShape()
    {
        var originalJson = File.ReadAllText(FixturePath);
        var character = JsonSerializer.Deserialize<CharacterEquipment>(originalJson);

        var reserialized = JsonSerializer.Serialize(character);

        var expected = JsonNode.Parse(originalJson);
        var actual = JsonNode.Parse(reserialized);
        Assert.True(JsonNode.DeepEquals(expected, actual),
            $"Round-tripped JSON did not match schema shape.\nExpected: {expected}\nActual: {actual}");
    }

    [Fact]
    public void Rarity_UnrecognizedValue_FallsBackToUnknownInsteadOfThrowing()
    {
        const string json = """{"name":"Mystery Item","rarity":"Nonsense","quality":"Normal","itemPower":1,"affixes":[]}""";

        var item = JsonSerializer.Deserialize<EquipmentItem>(json);

        Assert.NotNull(item);
        Assert.Equal(ItemRarity.Unknown, item!.Rarity);
    }
}
