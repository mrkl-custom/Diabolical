using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using Diabolical.Models;

namespace Diabolical.Services.Mcp;

/// <summary>
/// set_slot_target's "target" argument. Separate from <see cref="GearTarget"/> because this
/// type is the tool's documentation: the SDK turns the descriptions into the JSON schema the
/// assistant sees. Anything optional may be left out or null. Unknown fields are collected so
/// they can be rejected by name, instead of being dropped silently.
/// </summary>
public sealed class GearTargetInput
{
    [JsonPropertyName("base")]
    [Description("Required. The item to look for.")]
    public GearTargetBaseInput? Base { get; set; }

    [JsonPropertyName("affixes")]
    [Description(
        "Wanted affixes, in the same { text, greaterAffix } shape as a scanned item's, so the two compare line by line. " +
        "A Unique's or Mythic's affixes are fixed, so there the list just says which ones should be Greater Affixes. " +
        "Tempers don't go here.")]
    public List<GearTargetAffixInput>? Affixes { get; set; }

    [JsonPropertyName("tempers")]
    [Description("Wanted Tempering lines, kept apart from affixes. One string per temper, e.g. \"Damage Over Time\".")]
    public List<string>? Tempers { get; set; }

    [JsonPropertyName("masterwork")]
    [Description("Masterworking goal, free text, e.g. \"Max rank (25)\". Empty if it doesn't matter.")]
    public string? Masterwork { get; set; }

    [JsonPropertyName("power")]
    [Description("Name of the wanted Legendary aspect. Leave empty for a Unique or Mythic, whose power is built in.")]
    public string? Power { get; set; }

    [JsonPropertyName("source")]
    [Description("Where the item most likely comes from (boss, activity, crafting), free text.")]
    public string? Source { get; set; }

    [JsonPropertyName("notes")]
    [Description(
        "Anything else, free text: why this is the goal, what is still missing, acceptable alternatives, " +
        "wanted gems or runewords (there is no sockets field), and for ring, weapon and charm which piece this is about.")]
    public string? Notes { get; set; }

    [JsonPropertyName("priority")]
    [Description(
        "Upgrade rank across all of the character's targets, a whole number from 1; 1 = the user's next upgrade. " +
        "The targets at that rank and below move down one, and a number past the end means last. " +
        "Left out: a replaced target keeps its rank, a new one goes last.")]
    public int? Priority { get; set; }

    [JsonPropertyName("priorityReason")]
    [Description("Why it ranks there, short free text, e.g. \"biggest damage gain\" or \"cheap: one Cube craft\".")]
    public string? PriorityReason { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }

    public GearTarget ToGearTarget()
    {
        // A target read back, edited and resent still has updatedAt; the app overwrites it anyway.
        RejectUnknown(Unknown?.Keys.Where(key => key != "updatedAt"), "target",
            "base, affixes, tempers, masterwork, power, source, notes, priority, priorityReason");

        if (Base is null)
        {
            throw new GearTargetException("target.base is required, with at least a rarity.");
        }

        if (Priority < 1)
        {
            throw new GearTargetException(GearTargetService.PriorityRule(Priority));
        }

        RejectUnknown(Base.Unknown?.Keys, "target.base", "rarity, uniqueName, itemType, ancestral");

        var affixes = Affixes ?? [];
        foreach (var affix in affixes)
        {
            RejectUnknown(affix?.Unknown?.Keys, "target.affixes", "text, greaterAffix");
            if (string.IsNullOrWhiteSpace(affix?.Text))
            {
                throw new GearTargetException("Every entry in target.affixes needs a text.");
            }
        }

        return new GearTarget
        {
            Base = new GearTargetBase
            {
                Rarity = Base.Rarity ?? "",
                UniqueName = Base.UniqueName ?? "",
                ItemType = Base.ItemType ?? "",
                Ancestral = Base.Ancestral ?? false,
            },
            Affixes = affixes.Select(a => new ItemAffix { Text = a.Text!, GreaterAffix = a.GreaterAffix ?? false }).ToList(),
            Tempers = (Tempers ?? []).Where(t => !string.IsNullOrWhiteSpace(t)).ToList(),
            Masterwork = Masterwork ?? "",
            Power = Power ?? "",
            Source = Source ?? "",
            Notes = Notes ?? "",
            Priority = Priority ?? 0,
            PriorityReason = PriorityReason ?? "",
        };
    }

    private static void RejectUnknown(IEnumerable<string>? keys, string where, string known)
    {
        var unknown = keys?.ToList() ?? [];
        if (unknown.Count > 0)
        {
            throw new GearTargetException($"Unknown field(s) in {where}: {string.Join(", ", unknown)}. Known fields: {known}.");
        }
    }
}

public sealed class GearTargetBaseInput
{
    [JsonPropertyName("rarity")]
    [Description(
        "Required. One of: Any, Legendary, Unique, Mythic. Any = rarity doesn't matter, only the stats (and power, if given); " +
        "Legendary = a Legendary, usually with the aspect named in power; Unique = the specific Unique in uniqueName; " +
        "Mythic = the specific Mythic Unique in uniqueName (same value as a scanned Mythic item's rarity).")]
    public string? Rarity { get; set; }

    [JsonPropertyName("uniqueName")]
    [Description("The Unique's or Mythic's name. Empty for Any and Legendary.")]
    public string? UniqueName { get; set; }

    [JsonPropertyName("itemType")]
    [Description(
        "As generic as the goal is. Armor and jewelry: just the slot (\"Amulet\", \"Helm\"). " +
        "Weapons: the weapon type (\"Dagger\", \"Two-Handed Mace\"), because it matters there.")]
    public string? ItemType { get; set; }

    [JsonPropertyName("ancestral")]
    [Description("True if it must be Ancestral. Default false.")]
    public bool? Ancestral { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }
}

public sealed class GearTargetAffixInput
{
    [JsonPropertyName("text")]
    [Description(
        "The stat name as the in-game tooltip words it, e.g. \"Maximum Life\". " +
        "Leave roll numbers out unless a minimum roll is the point.")]
    public string? Text { get; set; }

    [JsonPropertyName("greaterAffix")]
    [Description("True means \"want this as a Greater Affix\". Default false.")]
    public bool? GreaterAffix { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }
}
