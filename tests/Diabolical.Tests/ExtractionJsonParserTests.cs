using Diabolical.Services;

namespace Diabolical.Tests;

public class ExtractionJsonParserTests
{
    [Fact]
    public void ParseItemJson_ImprintedPrefix_IsStrippedFromSpecialEffects()
    {
        const string json = """
            {"slot":"weapon","name":"Test","rarity":"Legendary","quality":"Normal","itemPower":700,
             "affixes":[],"specialEffects":["Imprinted: While channeling a Skill, all damage is increased."],
             "transfigured":false,"modifiable":true}
            """;

        var result = ExtractionJsonParser.ParseItemJson(json, "TestProvider");

        Assert.True(result.Success);
        Assert.Equal(
            "While channeling a Skill, all damage is increased.",
            Assert.Single(result.Item!.SpecialEffects));
    }

    [Fact]
    public void ParseItemJson_SpecialEffectWithoutPrefix_IsLeftUntouched()
    {
        const string json = """
            {"slot":"gloves","name":"Test","rarity":"Unique","quality":"Normal","itemPower":700,
             "affixes":[],"specialEffects":["Blood Surge deals increased damage."],
             "transfigured":false,"modifiable":true}
            """;

        var result = ExtractionJsonParser.ParseItemJson(json, "TestProvider");

        Assert.True(result.Success);
        Assert.Equal("Blood Surge deals increased damage.", Assert.Single(result.Item!.SpecialEffects));
    }

    [Fact]
    public void ParseItemJson_SetCountLineFlaggedAsGreaterAffix_IsCleared()
    {
        const string json = """
            {"slot":"amulet","name":"Test","nameSunbursts":1,"rarity":"Legendary","quality":"Ancestral","itemPower":900,
             "affixes":[
               {"bullet":"orange-sunburst","text":"x35% Vulnerable Damage Multiplier","greaterAffix":true},
               {"bullet":"orange-sunburst","text":"+1 Set count to Spellbound Steel.","greaterAffix":true}],
             "specialEffects":[],"transfigured":false,"modifiable":true,"horadric":true,"talismanSet":"Spellbound Steel"}
            """;

        var result = ExtractionJsonParser.ParseItemJson(json, "TestProvider");

        Assert.True(result.Success);
        Assert.True(result.Item!.Affixes[0].GreaterAffix);
        Assert.False(result.Item.Affixes[1].GreaterAffix);
    }

    [Fact]
    public void ParseItemJson_HoradricItemWithTalismanSet_PopulatesBothFields()
    {
        const string json = """
            {"slot":"ring","name":"Example Band of Illustration","itemType":"Ancestral Horadric Legendary Ring",
             "rarity":"Legendary","quality":"Ancestral","itemPower":925,
             "affixes":[{"text":"+1 Set Count to Example Covenant of Illustration","greaterAffix":false}],
             "specialEffects":[],"transfigured":false,"modifiable":true,
             "horadric":true,"talismanSet":"Example Covenant of Illustration"}
            """;

        var result = ExtractionJsonParser.ParseItemJson(json, "TestProvider");

        Assert.True(result.Success);
        var item = result.Item!.ToEquipmentItem();
        Assert.True(item.Horadric);
        Assert.Equal("Example Covenant of Illustration", item.TalismanSet);
    }

    [Fact]
    public void ParseItemJson_MissingHoradricAndTalismanSetFields_DefaultsToFalseAndEmpty()
    {
        // Mirrors a weaker vision model that doesn't emit the new fields yet.
        const string json = """
            {"slot":"charm","name":"Test Charm","rarity":"Legendary","quality":"Normal","itemPower":650,
             "affixes":[],"specialEffects":[],"transfigured":false,"modifiable":true}
            """;

        var result = ExtractionJsonParser.ParseItemJson(json, "TestProvider");

        Assert.True(result.Success);
        var item = result.Item!.ToEquipmentItem();
        Assert.False(item.Horadric);
        Assert.Equal(string.Empty, item.TalismanSet);
    }

    [Fact]
    public void ParseItemJson_AffixWithBulletScratchField_DeserializesIgnoringIt()
    {
        // The extraction prompt asks the model to emit a "bullet" field per affix as a
        // forced visual-inspection step; the app must tolerate and discard it.
        const string json = """
            {"slot":"helm","name":"Test","rarity":"Rare","quality":"Normal","itemPower":700,
             "affixes":[{"bullet":"orange-sunburst","text":"+100 Strength","greaterAffix":true}],
             "specialEffects":[],"transfigured":false,"modifiable":true}
            """;

        var result = ExtractionJsonParser.ParseItemJson(json, "TestProvider");

        Assert.True(result.Success);
        var affix = Assert.Single(result.Item!.Affixes);
        Assert.Equal("+100 Strength", affix.Text);
        Assert.True(affix.GreaterAffix);
    }
}
