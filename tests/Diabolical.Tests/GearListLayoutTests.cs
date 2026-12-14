using System.ComponentModel;
using System.Windows.Data;
using Diabolical.Models;
using Diabolical.Services;
using Diabolical.Views;

namespace Diabolical.Tests;

public class GearListLayoutTests
{
    private static readonly string[] GameOrder =
        ["helm", "chest", "gloves", "pants", "boots", "weapon", "amulet", "ring", "seal", "charm"];

    private static GearGrouping Grouping(string label) => GearListLayout.CreateGroupings().Single(g => g.Label == label);

    private static EquipmentRow Row(
        string slot = "helm", ItemRarity rarity = ItemRarity.Rare, ItemQuality quality = ItemQuality.Normal, int? priority = null) =>
        new(slot, "Item", rarity, quality, 900, new EquipmentItem(), priority, null, 0);

    /// <summary>Groups as the list shows them, from a real collection view (no window needed).</summary>
    private static List<string> ShownGroups(string grouping, IEnumerable<EquipmentRow> rows, SortDescription? sort = null)
    {
        var view = new ListCollectionView(rows.ToList());
        if (sort is { } description)
        {
            view.SortDescriptions.Add(description);
        }

        view.GroupDescriptions.Add(Grouping(grouping));
        return view.Groups!.Cast<CollectionViewGroup>().Select(g => $"{((GearGroup)g.Name).Name} {g.ItemCount}").ToList();
    }

    [Fact]
    public void Groupings_AreTheDropdownOptions()
    {
        Assert.Equal(["None", "Slot category", "Rarity", "Quality", "Target"],
            GearListLayout.CreateGroupings().Select(g => g.ToString()));
        Assert.Contains(GearListLayout.CreateGroupings(), g => g.Label == GearListLayout.DefaultGrouping);
    }

    [Fact]
    public void SlotOrder_IsGameOrderAndCoversEveryCategory()
    {
        Assert.Equal(GameOrder, ItemDatabaseService.Categories.OrderBy(GearListLayout.SlotOrder));
        Assert.Equal(GearListLayout.SlotOrder("helm"), GearListLayout.SlotOrder("Helm"));
        Assert.True(GearListLayout.SlotOrder("typo") > GearListLayout.SlotOrder("charm"));
    }

    [Theory]
    [InlineData("helm", "Armor")]
    [InlineData("chest", "Armor")]
    [InlineData("gloves", "Armor")]
    [InlineData("pants", "Armor")]
    [InlineData("boots", "Armor")]
    [InlineData("Weapon", "Weapons")]
    [InlineData("amulet", "Jewelry")]
    [InlineData("ring", "Jewelry")]
    [InlineData("seal", "Talisman")]
    [InlineData("charm", "Talisman")]
    [InlineData("typo", "Other")]
    public void SlotCategory_MapsEverySlot(string slot, string expected) =>
        Assert.Equal(expected, Grouping("Slot category").GroupOf(Row(slot)).Name);

    [Fact]
    public void Groups_KeepTheirFixedOrderWhateverTheRowOrderOrSort()
    {
        var slots = GameOrder.Reverse().Append("charm").Select(slot => Row(slot)).ToList();
        Assert.Equal(["Armor 5", "Weapons 1", "Jewelry 2", "Talisman 3"], ShownGroups("Slot category", slots));
        Assert.Equal(["Armor 5", "Weapons 1", "Jewelry 2", "Talisman 3"],
            ShownGroups("Slot category", slots, new SortDescription("Slot", ListSortDirection.Descending)));

        Assert.Equal(["Mythic 1", "Unique 1", "Legendary 1", "Rare 1", "Magic 1", "Common 1", "Other 1"],
            ShownGroups("Rarity", Enum.GetValues<ItemRarity>().Select(rarity => Row(rarity: rarity))));
        Assert.Equal(["Ancestral 1", "Normal 2"],
            ShownGroups("Quality", [Row(), Row(), Row(quality: ItemQuality.Ancestral)]));
        Assert.Equal(["Ranked 1", "No target 2"], ShownGroups("Target", [Row(), Row(), Row(priority: 3)]));
    }

    [Fact]
    public void Groups_EmptyOnesAreNotShown() =>
        Assert.Equal(["Weapons 1"], ShownGroups("Slot category", [Row("weapon")]));

    [Fact]
    public void Groups_AreReusedSoCollapsedStateSurvivesARefill()
    {
        var grouping = Grouping("Slot category");
        grouping.GroupOf(Row("helm")).IsExpanded = false;

        Assert.False(grouping.GroupOf(Row("boots")).IsExpanded);
        Assert.True(grouping.GroupOf(Row("ring")).IsExpanded);
    }

    [Theory]
    [InlineData(ItemQuality.Ancestral, 2, "Ancestral (2)")]
    [InlineData(ItemQuality.Ancestral, 0, "Ancestral")]
    [InlineData(ItemQuality.Normal, 0, "Normal")]
    [InlineData(ItemQuality.Normal, 1, "Normal")]
    public void QualityText_CountsGreaterAffixesOnAncestralItemsOnly(ItemQuality quality, int greaterAffixes, string expected)
    {
        var affixes = Enumerable.Range(0, greaterAffixes).Select(_ => new ItemAffix { GreaterAffix = true })
            .Append(new ItemAffix()).ToList();
        var row = Row(quality: quality) with { Item = new EquipmentItem { Affixes = affixes } };

        Assert.Equal(expected, row.QualityText);
        Assert.Equal(quality.ToString(), Grouping("Quality").GroupOf(row).Name);
    }

    [Fact]
    public void Rows_AreInGameOrderAndKeepStoredOrderWithinASlot()
    {
        var character = new CharacterEquipment();
        foreach (var slot in GameOrder.Reverse())
        {
            character.Equipment[slot] = [new EquipmentItem { Name = "Z" }];
        }

        character.Equipment["ring"].Add(new EquipmentItem { Name = "A" });

        var rows = EquipmentRow.Build(character, new CharacterTargets());

        Assert.Equal(GameOrder, rows.Select(row => row.Slot).Distinct());
        Assert.Equal(["Z", "A"], rows.Where(row => row.Slot == "ring").Select(row => row.Name));
        Assert.Equal(Enumerable.Range(0, rows.Count), rows.Select(row => row.Position));
    }
}
