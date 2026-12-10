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
