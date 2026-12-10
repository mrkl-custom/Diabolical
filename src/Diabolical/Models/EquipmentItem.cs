using System.Text.Json.Serialization;

namespace Diabolical.Models;

public class EquipmentItem
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("itemType")]
    public string ItemType { get; set; } = string.Empty;

    [JsonPropertyName("rarity")]
    [JsonConverter(typeof(ItemRarityJsonConverter))]
    public ItemRarity Rarity { get; set; }

    [JsonPropertyName("quality")]
    [JsonConverter(typeof(ItemQualityJsonConverter))]
    public ItemQuality Quality { get; set; }

    [JsonPropertyName("itemPower")]
    public int ItemPower { get; set; }

    /// <summary>
    /// The tooltip's numeric "Quality" stat (masterworking quality) — a separate axis from
    /// the Normal/Ancestral <see cref="Quality"/> field above, which shares the same word by
    /// coincidence. Normally 0-25 (masterworking upgrade ranks), but Transfiguration can push
    /// it higher, so no upper bound is enforced here.
    /// </summary>
    [JsonPropertyName("masterworkingQuality")]
    public int MasterworkingQuality { get; set; }

    [JsonPropertyName("affixes")]
    public List<ItemAffix> Affixes { get; set; } = new();

    [JsonPropertyName("specialEffects")]
    public List<string> SpecialEffects { get; set; } = new();

    [JsonPropertyName("sockets")]
    public List<string> Sockets { get; set; } = new();

    [JsonPropertyName("transfigured")]
    public bool Transfigured { get; set; }

    [JsonPropertyName("modifiable")]
    public bool Modifiable { get; set; } = true;

    /// <summary>
    /// True when the item is a Season 16 Horadric item (the word "Horadric" appears on its
    /// type line). The item's green Horadric line itself still lives in <see cref="Affixes"/>
    /// in tooltip order like any other stat line — this flag only marks the item. Defaults to
    /// false, so character files saved before this field existed still load unchanged.
    /// </summary>
    [JsonPropertyName("horadric")]
    public bool Horadric { get; set; }

    /// <summary>
    /// The Talisman set this item belongs to or feeds, verbatim (e.g. "Berserker's Crucible"),
    /// or "" when none — a Charm's own set, or the set named by a Horadric item's Horadric
    /// line. One set per item. Defaults to "", so character files saved before this field
    /// existed still load unchanged.
    /// </summary>
    [JsonPropertyName("talismanSet")]
    public string TalismanSet { get; set; } = string.Empty;
}
