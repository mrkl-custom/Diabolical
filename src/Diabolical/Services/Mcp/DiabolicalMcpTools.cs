using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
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
/// The MCP server's tools (CLAUDE.md "MCP Server"): three read the scanned gear, four
/// read/write Gear Targets. Scanned gear is never written from here. Plain methods over
/// <see cref="ItemDatabaseService"/> and <see cref="GearTargetService"/>, so they can be unit
/// tested without starting Kestrel. Output reuses their serializers so it matches Export and
/// Quick Copy.
/// Failures throw <see cref="McpException"/>, whose message the SDK hands to the caller
/// as a tool error.
/// </summary>
[McpServerToolType]
public sealed class DiabolicalMcpTools(ItemDatabaseService database, GearTargetService targetStore, McpActivityLog log)
{
    /// <summary>Sent to every client on connect. Field-level guidance lives in the tool descriptions.</summary>
    public const string ServerInstructions =
        "Diabolical holds Diablo 4 gear scanned from the user's game (read-only) and per-slot upgrade targets that " +
        "you maintain. Targets are your own planning notes for this user. Read a slot's target before suggesting " +
        "upgrades for it. When you and the user settle on a new goal for a slot, save it with set_slot_target; " +
        "clear it with clear_slot_target when the goal is met or dropped. get_equipment returns the scanned items " +
        "and the targets together: compare them line by line. Each target has a priority rank across the whole " +
        "character; 1 is the user's next upgrade. When you add a target or one is met, place it in the ranking " +
        "deliberately and give a short priorityReason. Use set_target_priority to re-rank.";

    private const string SlotDescription =
        "Equipment category: helm, chest, gloves, pants, boots, amulet, ring, weapon, seal or charm.";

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
        "Returns one Diablo 4 character's full saved gear as JSON: { character, class, lastUpdated, equipment, targets }, " +
        "where equipment maps each category (helm, chest, gloves, pants, boots, amulet, ring, weapon, seal, charm) " +
        "to an array of items with name, itemType, rarity, quality, itemPower, masterworkingQuality, affixes " +
        "(text + greaterAffix), specialEffects, sockets, transfigured, modifiable, horadric and talismanSet. " +
        "Categories with nothing captured are absent. targets maps the same categories to the upgrade goals saved with " +
        "set_slot_target ({} when there are none), the category holding the next upgrade (priority 1) first. This is the same JSON as the app's Export.")]
    public async Task<string> GetEquipment(
        [Description("Character name, as returned by list_characters (case-insensitive).")] string character,
        CancellationToken cancellationToken = default)
    {
        log.Write($"MCP: get_equipment({character})");
        var loaded = await LoadAsync(character, cancellationToken);
        return await WithTargetErrorsAsync(character,
            () => targetStore.SerializeWithTargetsAsync(character, loaded, cancellationToken));
    }

    [McpServerTool(Name = "get_slot", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Returns the items in one equipment category of a Diablo 4 character as a JSON array. Each item has " +
        "its category inlined as a leading \"slot\" property, followed by the same fields as get_equipment. " +
        "ring (up to 2), weapon (up to 4) and charm (up to 6) can return several items; other categories return one.")]
    public async Task<string> GetSlot(
        [Description("Character name, as returned by list_characters (case-insensitive).")] string character,
        [Description(SlotDescription)] string slot,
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

    [McpServerTool(Name = "get_targets", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Returns a Diablo 4 character's upgrade targets as JSON: { character, lastUpdated, targets }, where targets maps " +
        "each category to an array of goals in the shape set_slot_target takes, plus an updatedAt. Each goal has a " +
        "priority, its upgrade rank across the whole character: 1 is the user's next upgrade. Categories are ordered by " +
        "their best rank. Inside a category, an entry's position is its index, whatever its rank. Targets are not paired with specific scanned items. When the character has no targets, " +
        "the answer also has an example showing what a good one looks like (an illustration, not a recommendation).")]
    public async Task<string> GetTargets(
        [Description("Character name, as returned by list_characters (case-insensitive).")] string character,
        CancellationToken cancellationToken = default)
    {
        log.Write($"MCP: get_targets({character})");
        var name = ResolveCharacter(character);
        var targets = await WithTargetErrorsAsync(name, () => targetStore.LoadAsync(name, cancellationToken));

        var node = JsonSerializer.SerializeToNode(targets, SummaryOptions)!.AsObject();
        if (targets.Targets.Values.All(list => list.Count == 0))
        {
            node["example"] = JsonNode.Parse(ExampleTarget);
        }

        return node.ToJsonString(SummaryOptions);
    }

    [McpServerTool(Name = "set_slot_target", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false)]
    [Description(
        "Saves one upgrade target for a Diablo 4 character's slot, creating it or replacing an existing one completely " +
        "(fields you leave out end up empty instead of being kept from the old target; only priority is kept). Use it when you and the user settle " +
        "on what to chase next in that slot. Only the planning notes change; scanned gear is never touched. " +
        "Returns the category's targets after the change, the index that was written, and the character's new ranking.")]
    public async Task<string> SetSlotTarget(
        [Description("Character name, as returned by list_characters (case-insensitive).")] string character,
        [Description(SlotDescription)] string slot,
        [Description("The complete target. Text values are free-form; only the field names and base.rarity are checked.")] GearTargetInput target,
        [Description(
            "0-based position within the category. Omit it for single-item categories (their one target is replaced). " +
            "For ring (max 2), weapon (max 4) and charm (max 6), omit it to add a target, or pass it to replace one.")] int? index = null,
        CancellationToken cancellationToken = default)
    {
        log.Write($"MCP: set_slot_target({character}, {slot})");
        var name = ResolveCharacter(character);
        var (written, all) = await WithTargetErrorsAsync(name,
            () => targetStore.SetAsync(name, slot,
                target?.ToGearTarget() ?? throw new GearTargetException("target is required."), index, cancellationToken));
        return SerializeChange(name, slot, written, all);
    }

    [McpServerTool(Name = "set_target_priority", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Moves one existing upgrade target to another rank without resending it. Ranks go across all of the character's " +
        "targets and always stay 1, 2, 3...: the others shift to make room. Returns the category's targets and the " +
        "character's new ranking.")]
    public async Task<string> SetTargetPriority(
        [Description("Character name, as returned by list_characters (case-insensitive).")] string character,
        [Description(SlotDescription)] string slot,
        [Description("The new rank, a whole number from 1; 1 = the user's next upgrade. A number past the end means last.")] int priority,
        [Description("0-based position of the target within the category. May be left out when the category has one target.")] int? index = null,
        [Description("Why it ranks there, short free text. Left out: the current reason is kept. Empty: it is cleared.")] string? priorityReason = null,
        CancellationToken cancellationToken = default)
    {
        log.Write($"MCP: set_target_priority({character}, {slot}, #{priority})");
        var name = ResolveCharacter(character);
        var (moved, all) = await WithTargetErrorsAsync(name,
            () => targetStore.SetPriorityAsync(name, slot, priority, index, priorityReason, cancellationToken));
        return SerializeChange(name, slot, moved, all);
    }

    [McpServerTool(Name = "clear_slot_target", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false)]
    [Description(
        "Deletes upgrade targets from one slot of a Diablo 4 character, for when a goal is met or dropped. " +
        "Scanned gear is never touched. Returns the targets left in the category (later ones move down one index) and the " +
        "character's new ranking, with the gap closed.")]
    public async Task<string> ClearSlotTarget(
        [Description("Character name, as returned by list_characters (case-insensitive).")] string character,
        [Description(SlotDescription)] string slot,
        [Description("0-based position of the target to delete. Omit it to delete every target in the category.")] int? index = null,
        CancellationToken cancellationToken = default)
    {
        log.Write($"MCP: clear_slot_target({character}, {slot})");
        var name = ResolveCharacter(character);
        var remaining = await WithTargetErrorsAsync(name,
            () => targetStore.ClearAsync(name, slot, index, cancellationToken));
        return SerializeChange(name, slot, null, remaining);
    }

    /// <summary>Deliberately made-up names, so it can't be mistaken for advice or copied as a real goal.</summary>
    private const string ExampleTarget = """
        {
          "slot": "helm",
          "target": {
            "base": { "rarity": "Legendary", "uniqueName": "", "itemType": "Helm", "ancestral": true },
            "affixes": [
              { "text": "Maximum Life", "greaterAffix": true },
              { "text": "Cooldown Reduction", "greaterAffix": false }
            ],
            "tempers": ["Example Temper Line"],
            "masterwork": "Max rank (25)",
            "power": "Aspect of Illustration",
            "source": "Where it most likely drops or how it is crafted",
            "notes": "Why this is the goal, what the current item lacks, and any wanted gems or runeword.",
            "priority": 1,
            "priorityReason": "Why this one comes next, in a few words"
          }
        }
        """;

    private static string SerializeChange(string character, string slot, int? index, CharacterTargets all)
    {
        var category = slot.Trim().ToLowerInvariant();
        var node = new JsonObject { ["character"] = character, ["slot"] = category };
        if (index is not null)
        {
            node["index"] = index;
        }

        node["targets"] = JsonSerializer.SerializeToNode(all.Targets.GetValueOrDefault(category) ?? [], SummaryOptions);

        // One write can shift targets in other categories, so show where everything ended up.
        node["ranking"] = new JsonArray(all.Targets
            .SelectMany(entry => entry.Value.Select((target, i) => (entry.Key, Index: i, Target: target)))
            .OrderBy(entry => entry.Target.Priority)
            .Select(entry => (JsonNode)new JsonObject
            {
                ["priority"] = entry.Target.Priority,
                ["slot"] = entry.Key,
                ["index"] = entry.Index,
                ["item"] = entry.Target.Base.UniqueName.Length > 0 ? entry.Target.Base.UniqueName : entry.Target.Base.ItemType,
            })
            .ToArray());
        return node.ToJsonString(SummaryOptions);
    }

    /// <summary>Turns the targets store's failures into tool errors the caller can act on.</summary>
    private static async Task<T> WithTargetErrorsAsync<T>(string character, Func<Task<T>> action)
    {
        try
        {
            return await action();
        }
        catch (GearTargetException ex)
        {
            throw new McpException(ex.Message);
        }
        catch (JsonException ex)
        {
            throw new McpException(
                $"'{character}'s targets file is corrupted and was left untouched; the user has to fix or delete it " +
                $"in data/targets. {ex.Message}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new McpException($"'{character}'s targets file couldn't be accessed; try again. {ex.Message}");
        }
    }

    /// <summary>
    /// For arguments of the wrong JSON type, which fail before the tool runs: the SDK would only
    /// say "an error occurred", so the host's call filter sends this instead.
    /// </summary>
    public static string DescribeArgumentError(Exception ex)
    {
        var reason = (ex as JsonException ?? ex.InnerException as JsonException ?? ex).Message;
        var hint = reason.Contains("Int32") ? " priority must be a whole number from 1, index a whole number from 0." : "";
        return $"Arguments don't match the tool's input schema.{hint} {reason}";
    }

    private string ResolveCharacter(string character)
    {
        if (database.ResolveCharacterName(character) is { } match)
        {
            return match;
        }

        var names = database.ListCharacterNames();
        var known = names.Count == 0 ? "none (no characters saved yet)" : string.Join(", ", names);
        throw new McpException($"No saved character named '{character}'. Known characters: {known}.");
    }

    private async Task<CharacterEquipment> LoadAsync(string character, CancellationToken cancellationToken)
    {
        var match = ResolveCharacter(character);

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
