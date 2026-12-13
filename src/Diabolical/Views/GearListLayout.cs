using System.Collections;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;
using Diabolical.Models;

namespace Diabolical.Views;

/// <summary>
/// How the gear list is ordered and grouped (CLAUDE.md "Gear list grouping and sorting"): the
/// one place for game order, the slot categories and every Group by option's groups.
/// </summary>
public static class GearListLayout
{
    /// <summary>Slot categories and their slots. Read top to bottom, the slots are in game order.</summary>
    private static readonly (string Name, string[] Slots)[] SlotCategories =
    [
        ("Armor", ["helm", "chest", "gloves", "pants", "boots"]),
        ("Weapons", ["weapon"]),
        ("Jewelry", ["amulet", "ring"]),
        ("Talisman", ["seal", "charm"]),
    ];

    private static readonly List<string> GameOrder = SlotCategories.SelectMany(category => category.Slots).ToList();

    /// <summary>Position in game order; a slot this doesn't know (typed in by hand) comes last.</summary>
    public static int SlotOrder(string slot)
    {
        var index = GameOrder.FindIndex(known => known.Equals(slot, StringComparison.OrdinalIgnoreCase));
        return index < 0 ? GameOrder.Count : index;
    }

    /// <summary>
    /// The Group by options, in dropdown order. A new set each call: the groups carry their
    /// collapsed state, which lives as long as the window that asked for them.
    /// </summary>
    public static IReadOnlyList<GearGrouping> CreateGroupings() =>
    [
        new("None", [], _ => ""),
        new("Slot category", SlotCategories.Select(category => category.Name),
            row => SlotCategories.FirstOrDefault(category =>
                category.Slots.Contains(row.Slot, StringComparer.OrdinalIgnoreCase)).Name),
        new("Rarity",
            new[] { ItemRarity.Mythic, ItemRarity.Unique, ItemRarity.Legendary, ItemRarity.Rare, ItemRarity.Magic, ItemRarity.Common }
                .Select(rarity => rarity.ToString()),
            row => row.Rarity.ToString()),
        new("Quality", [nameof(ItemQuality.Ancestral), nameof(ItemQuality.Normal)], row => row.Quality.ToString()),
        new("Target", ["Ranked", "No target"], row => row.Priority is null ? "No target" : "Ranked"),
    ];

    public const string DefaultGrouping = "Slot category";
}

/// <summary>
/// One group header. The same object is reused every time the list is refilled, which is what
/// keeps a collapsed group collapsed.
/// </summary>
public sealed class GearGroup(string name, int order)
{
    public string Name { get; } = name;
    public int Order { get; } = order;
    public bool IsExpanded { get; set; } = true;
}

/// <summary>
/// One Group by option, usable directly as the list's GroupDescription. Groups keep their fixed
/// order whatever the row sort; WPF only creates the ones that have rows.
/// </summary>
public sealed class GearGrouping : GroupDescription
{
    private readonly Func<EquipmentRow, string?> _groupNameOf;

    public GearGrouping(string label, IEnumerable<string> groupNames, Func<EquipmentRow, string?> groupNameOf)
    {
        Label = label;
        // "Other" only shows up for values outside the known ones, e.g. an unreadable rarity.
        Groups = groupNames.Append("Other").Select((name, order) => new GearGroup(name, order)).ToList();
        _groupNameOf = groupNameOf;
        CustomSort = new GroupOrderComparer();
    }

    public string Label { get; }
    public IReadOnlyList<GearGroup> Groups { get; }

    public GearGroup GroupOf(EquipmentRow row)
    {
        var name = _groupNameOf(row);
        return Groups.FirstOrDefault(group => group.Name == name) ?? Groups[^1];
    }

    public override object GroupNameFromItem(object item, int level, CultureInfo culture) => GroupOf((EquipmentRow)item);

    /// <summary>What the Group by dropdown shows.</summary>
    public override string ToString() => Label;

    private sealed class GroupOrderComparer : IComparer
    {
        public int Compare(object? x, object? y) => OrderOf(x).CompareTo(OrderOf(y));

        private static int OrderOf(object? value) =>
            ((value as CollectionViewGroup)?.Name ?? value) is GearGroup group ? group.Order : int.MaxValue;
    }
}
