using System.Text.Json.Serialization;

namespace Diabolical.Models;

/// <summary>One character's targets file, data/targets/{name}.json (CLAUDE.md "Gear Targets").</summary>
public class CharacterTargets
{
    [JsonPropertyName("character")]
    public string Character { get; set; } = string.Empty;

    /// <summary>Null only for a character that has never had a target (no file on disk).</summary>
    [JsonPropertyName("lastUpdated")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? LastUpdated { get; set; }

    /// <summary>
    /// Keyed by the same categories as CharacterEquipment.Equipment. GearTargetService keeps the
    /// categories in order of their best rank; inside one, targets stay positional.
    /// </summary>
    [JsonPropertyName("targets")]
    public Dictionary<string, List<GearTarget>> Targets { get; set; } = new();

    /// <summary>The category's highest-ranked target (lowest number), or null when it has none.</summary>
    public GearTarget? BestIn(string category) =>
        Targets.GetValueOrDefault(category.ToLowerInvariant())?.MinBy(target => target.Priority);
}

/// <summary>
/// A "what I want in this slot next" goal. Everything except <see cref="GearTargetBase.Rarity"/>
/// is plain text the assistant wrote, never checked against game data.
/// </summary>
public class GearTarget
{
    [JsonPropertyName("base")]
    public GearTargetBase Base { get; set; } = new();

    [JsonPropertyName("affixes")]
    public List<ItemAffix> Affixes { get; set; } = new();

    [JsonPropertyName("tempers")]
    public List<string> Tempers { get; set; } = new();

    [JsonPropertyName("masterwork")]
    public string Masterwork { get; set; } = string.Empty;

    [JsonPropertyName("power")]
    public string Power { get; set; } = string.Empty;

    [JsonPropertyName("source")]
    public string Source { get; set; } = string.Empty;

    [JsonPropertyName("notes")]
    public string Notes { get; set; } = string.Empty;

    /// <summary>
    /// Upgrade rank across all of the character's targets, 1 = chase next. GearTargetService keeps
    /// ranks unique and contiguous. 0 = not ranked (a file from before ranks existed, or a
    /// new target whose rank is still to be decided) and never leaves the service.
    /// </summary>
    [JsonPropertyName("priority")]
    public int Priority { get; set; }

    [JsonPropertyName("priorityReason")]
    public string PriorityReason { get; set; } = string.Empty;

    /// <summary>Set by GearTargetService on write, never by the caller.</summary>
    [JsonPropertyName("updatedAt")]
    public DateTime UpdatedAt { get; set; }
}

public class GearTargetBase
{
    /// <summary>One of GearTargetService.Rarities.</summary>
    [JsonPropertyName("rarity")]
    public string Rarity { get; set; } = string.Empty;

    [JsonPropertyName("uniqueName")]
    public string UniqueName { get; set; } = string.Empty;

    [JsonPropertyName("itemType")]
    public string ItemType { get; set; } = string.Empty;

    [JsonPropertyName("ancestral")]
    public bool Ancestral { get; set; }
}
