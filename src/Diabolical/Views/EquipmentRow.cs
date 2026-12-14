using Diabolical.Models;
using Diabolical.Services;

namespace Diabolical.Views;

/// <summary>
/// Flattened, display-only view of an equipped item for the equipment DataGrid — not part of
/// the persisted schema. Priority is the best rank among the targets of the item's category
/// (targets aren't paired with items, so every ring shows the same value), null when it has none.
/// Position is the row's place in the default order, which also settles ties in any other sort.
/// </summary>
public sealed record EquipmentRow(
    string Slot, string Name, ItemRarity Rarity, ItemQuality Quality, int ItemPower, EquipmentItem Item,
    int? Priority, string? PriorityToolTip, int Position)
{
    /// <summary>First sort key of the Priority column, so blank rows stay last in both directions.</summary>
    public bool HasNoPriority => Priority is null;

    /// <summary>
    /// Quality as the list shows it: an Ancestral item also gets its Greater Affix count, if any.
    /// Sorting and grouping use <see cref="Quality"/> itself.
    /// </summary>
    public string QualityText =>
        Quality == ItemQuality.Ancestral && Item.Affixes.Count(affix => affix.GreaterAffix) is > 0 and var count
            ? $"{Quality} ({count})"
            : Quality.ToString();

    public int SlotOrder => GearListLayout.SlotOrder(Slot);

    /// <summary>Rows in game order; items sharing a slot keep their stored order.</summary>
    public static List<EquipmentRow> Build(CharacterEquipment character, CharacterTargets targets) =>
        character.Equipment
            .SelectMany(entry =>
            {
                var best = targets.BestIn(entry.Key);
                var toolTip = best is null ? null : GearTargetFormatter.FormatSummary(best);
                return entry.Value.Select(item => new EquipmentRow(
                    entry.Key, item.Name, item.Rarity, item.Quality, item.ItemPower, item, best?.Priority, toolTip, 0));
            })
            .OrderBy(row => row.SlotOrder)
            .Select((row, position) => row with { Position = position })
            .ToList();
}
