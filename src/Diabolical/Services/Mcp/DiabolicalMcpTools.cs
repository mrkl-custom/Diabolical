using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Diabolical.Models;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Diabolical.Services.Mcp;

/// <summary>Where the MCP tools report each call; the host forwards it to the status list.</summary>
public sealed class McpActivityLog(Action<string> write)
{
    public void Write(string message) => write(message);
}

/// <summary>
/// The MCP server's three read-only tools (CLAUDE.md "MCP Server"). Plain methods over
/// <see cref="ItemDatabaseService"/>, so they can be unit tested without starting Kestrel.
/// Output reuses ItemDatabaseService's serializers so it matches Export and Quick Copy.
/// Failures throw <see cref="McpException"/>, whose message the SDK hands to the caller
/// as a tool error.
/// </summary>
[McpServerToolType]
public sealed class DiabolicalMcpTools(ItemDatabaseService database, McpActivityLog log)
{
    private static readonly JsonSerializerOptions SummaryOptions = new() { WriteIndented = true };

    [McpServerTool(Name = "list_characters", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Lists every Diablo 4 character saved in Diabolical, the user's local gear tracker. " +
        "Returns a JSON array of { character, class, lastUpdated } objects (lastUpdated is UTC ISO-8601). " +
        "Call this first to get exact character names for get_equipment and get_slot.")]
    public async Task<string> ListCharacters(CancellationToken cancellationToken = default)
    {
        log.Write("MCP: list_characters");

        var summaries = new List<CharacterSummary>();
        foreach (var name in database.ListCharacterNames())
        {
            try
            {
                var character = await database.LoadExistingAsync(name, cancellationToken);
                if (character is not null)
                {
                    summaries.Add(new CharacterSummary(name, character.Class, character.LastUpdated, null));
                }
            }
            catch (Exception ex) when (ex is JsonException or IOException)
            {
                summaries.Add(new CharacterSummary(name, null, null, $"Save file unreadable: {ex.Message}"));
            }
        }

        return JsonSerializer.Serialize(summaries, SummaryOptions);
    }

    [McpServerTool(Name = "get_equipment", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Returns one Diablo 4 character's full saved gear as JSON: { character, class, lastUpdated, equipment }, " +
        "where equipment maps each category (helm, chest, gloves, pants, boots, amulet, ring, weapon, seal, charm) " +
        "to an array of items with name, itemType, rarity, quality, itemPower, masterworkingQuality, affixes " +
        "(text + greaterAffix), specialEffects, sockets, transfigured, modifiable, horadric and talismanSet. " +
        "Categories with nothing captured are absent. This is the same JSON as the app's Export.")]
    public async Task<string> GetEquipment(
        [Description("Character name, as returned by list_characters (case-insensitive).")] string character,
        CancellationToken cancellationToken = default)
    {
        log.Write($"MCP: get_equipment({character})");
        var loaded = await LoadAsync(character, cancellationToken);
        return ItemDatabaseService.Serialize(loaded);
    }

    [McpServerTool(Name = "get_slot", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Returns the items in one equipment category of a Diablo 4 character as a JSON array. Each item has " +
        "its category inlined as a leading \"slot\" property, followed by the same fields as get_equipment. " +
        "ring (up to 2), weapon (up to 4) and charm (up to 6) can return several items; other categories return one.")]
    public async Task<string> GetSlot(
        [Description("Character name, as returned by list_characters (case-insensitive).")] string character,
        [Description("Equipment category: helm, chest, gloves, pants, boots, amulet, ring, weapon, seal or charm.")] string slot,
        CancellationToken cancellationToken = default)
    {
        log.Write($"MCP: get_slot({character}, {slot})");
        var loaded = await LoadAsync(character, cancellationToken);
        var key = slot.Trim().ToLowerInvariant();

        if (!loaded.Equipment.TryGetValue(key, out var items) || items.Count == 0)
        {
            var filled = loaded.Equipment.Where(kv => kv.Value.Count > 0).Select(kv => kv.Key).Order().ToList();
            var known = filled.Count == 0 ? "none (nothing captured yet)" : string.Join(", ", filled);
            throw new McpException($"'{loaded.Character}' has no items in slot '{slot}'. Slots with items: {known}.");
        }

        return ItemDatabaseService.SerializeItems(key, items);
    }

    /// <summary>
    /// Resolves the name against existing files only. Matching against the listed names (not
    /// building a path from raw input) also keeps a name like "..\x" from leaving the data folder.
    /// </summary>
    private async Task<CharacterEquipment> LoadAsync(string character, CancellationToken cancellationToken)
    {
        var names = database.ListCharacterNames();
        var match = names.FirstOrDefault(n => string.Equals(n, character.Trim(), StringComparison.OrdinalIgnoreCase));
        if (match is null)
        {
            var known = names.Count == 0 ? "none (no characters saved yet)" : string.Join(", ", names);
            throw new McpException($"No saved character named '{character}'. Known characters: {known}.");
        }

        try
        {
            return await database.LoadExistingAsync(match, cancellationToken)
                ?? throw new McpException($"'{match}'s save file disappeared while reading it; try again.");
        }
        catch (JsonException ex)
        {
            throw new McpException($"'{match}'s save file is corrupted and can't be read: {ex.Message}");
        }
        catch (IOException ex)
        {
            throw new McpException($"'{match}'s save file couldn't be read right now (it may be mid-save); try again. {ex.Message}");
        }
    }

    private sealed record CharacterSummary(
        [property: JsonPropertyName("character")] string Character,
        [property: JsonPropertyName("class"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Class,
        [property: JsonPropertyName("lastUpdated"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTime? LastUpdated,
        [property: JsonPropertyName("error"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Error);
}
