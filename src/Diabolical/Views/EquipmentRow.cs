using Diabolical.Models;
using Diabolical.Services;

namespace Diabolical.Views;

/// <summary>
/// Flattened, display-only view of an equipped item for the equipment DataGrid — not part of
/// the persisted schema. Priority is the best rank among the targets of the item's category
/// (targets aren't paired with items, so every ring shows the same value), null when it has none.
/// </summary>
public sealed record EquipmentRow(
    string Slot, string Name, ItemRarity Rarity, ItemQuality Quality, int ItemPower, EquipmentItem Item,
    int? Priority, string? PriorityToolTip)
{
    /// <summary>First sort key of the Priority column, so blank rows stay last in both directions.</summary>
    public bool HasNoPriority => Priority is null;

    public static List<EquipmentRow> Build(CharacterEquipment character, CharacterTargets targets) =>
        character.Equipment
            .SelectMany(entry =>
            {
                var best = targets.BestIn(entry.Key);
                var toolTip = best is null ? null : GearTargetFormatter.FormatSummary(best);
                return entry.Value.Select(item => new EquipmentRow(
                    entry.Key, item.Name, item.Rarity, item.Quality, item.ItemPower, item, best?.Priority, toolTip));
            })
            .OrderBy(row => row.Slot, StringComparer.OrdinalIgnoreCase)
            .ToList();
}
