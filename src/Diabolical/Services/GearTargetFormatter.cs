using System.Globalization;
using Diabolical.Models;

namespace Diabolical.Services;

/// <summary>Plain-text rendering of a category's targets for the item details Target panel.</summary>
public static class GearTargetFormatter
{
    public const string NoTarget = "No target set";

    public static string Format(IReadOnlyList<GearTarget> targets) =>
        targets.Count == 0
            ? NoTarget
            : string.Join(Environment.NewLine + Environment.NewLine,
                targets.Select((target, i) => (targets.Count > 1 ? $"{i + 1}. " : "") + FormatOne(target)));

    private static string FormatOne(GearTarget target)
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
