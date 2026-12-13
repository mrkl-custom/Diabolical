using System.Globalization;
using Diabolical.Models;

namespace Diabolical.Services;

/// <summary>Plain-text rendering of targets for the item details Target panel and the gear list.</summary>
public static class GearTargetFormatter
{
    public const string NoTarget = "No target set";

    /// <summary>One line naming the item, plus the reason for its rank when there is one.</summary>
    public static string FormatSummary(GearTarget target) =>
        $"#{target.Priority} {FormatBase(target.Base)}" +
        (string.IsNullOrWhiteSpace(target.PriorityReason) ? "" : Environment.NewLine + target.PriorityReason);

    /// <summary>The whole target except its rank and reason, which the panel shows separately.</summary>
    public static string Format(GearTarget target)
    {
        var lines = new List<string> { FormatBase(target.Base) };
        lines.AddRange(target.Affixes.Select(a => (a.GreaterAffix ? "  GA  " : "  -  ") + a.Text));
        AddField(lines, "Temper", string.Join(", ", target.Tempers));
        AddField(lines, "Masterwork", target.Masterwork);
        AddField(lines, "Power", target.Power);
        AddField(lines, "Source", target.Source);
        AddField(lines, "Notes", target.Notes);
        lines.Add("Updated " + target.UpdatedAt.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        return string.Join(Environment.NewLine, lines);
    }

    private static string FormatBase(GearTargetBase item)
    {
        var kind = string.Join(" ", new[]
            {
                item.Ancestral ? "Ancestral" : "",
                item.Rarity == "Any" ? "" : item.Rarity,
                item.ItemType
            }.Where(part => !string.IsNullOrWhiteSpace(part)));
        var text = string.Join(" - ", new[] { item.UniqueName, kind }.Where(part => !string.IsNullOrWhiteSpace(part)));
        return text.Length == 0 ? "Any item" : text;
    }

    private static void AddField(List<string> lines, string label, string value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            lines.Add($"{label}: {value}");
        }
    }
}
