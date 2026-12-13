using System.IO;
using System.Text.Json;
using Diabolical.Models;

namespace Diabolical.Services;

/// <summary>A target request that can't be carried out; the message is written for the caller.</summary>
public sealed class GearTargetException(string message) : Exception(message);

/// <summary>
/// Reads and writes Gear Targets, one file per character under data/targets/. Only characters
/// that already have an equipment file can have targets, and names are resolved against
/// <see cref="ItemDatabaseService.ListCharacterNames"/>, so no path is ever built from raw input.
/// Never writes to data/characters/.
///
/// Owns the upgrade ranking: whatever comes in, the targets it returns and saves have unique,
/// contiguous priorities 1..n across the character, and categories ordered by their best rank.
/// </summary>
public class GearTargetService(string targetsDirectory, ItemDatabaseService database)
{
    public static readonly IReadOnlyList<string> Rarities = ["Any", "Legendary", "Unique", "Mythic"];

    // Guards against runaway writes, not validation.
    private const int MaxTextLength = 4000;
    private const int MaxListEntries = 50;

    /// <summary>
    /// Shared by every instance: the MCP host and the UI each have their own, and on Windows a
    /// reader holding the file open would make the atomic swap fail.
    /// </summary>
    private static readonly SemaphoreSlim FileGate = new(1, 1);

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        RespectNullableAnnotations = true,
    };

    /// <summary>Raised with the character's name after a write, on the writer's thread.</summary>
    public event Action<string>? Changed;

    /// <summary>data/targets under the repo root (or next to the exe in a standalone copy).</summary>
    public static string DefaultDirectory => Path.Combine(RepoPaths.FindRepoRoot(), "data", "targets");

    /// <summary>
    /// The character's targets; empty when there is no targets file or no such saved character.
    /// A corrupted file throws <see cref="JsonException"/>.
    /// </summary>
    public async Task<CharacterTargets> LoadAsync(string characterName, CancellationToken cancellationToken = default)
    {
        var name = database.ResolveCharacterName(characterName);
        if (name is null)
        {
            return new CharacterTargets { Character = characterName };
        }

        await FileGate.WaitAsync(cancellationToken);
        try
        {
            return await ReadAsync(name, cancellationToken);
        }
        finally
        {
            FileGate.Release();
        }
    }

    /// <summary>
    /// Creates or replaces one target and returns its index and all the character's targets.
    /// Without an index, a single-item category's target is replaced and a multi-item one is
    /// appended to. Without a priority (0), a replaced target's rank is kept and a new one is last.
    /// </summary>
    public async Task<(int Index, CharacterTargets All)> SetAsync(
        string characterName, string slot, GearTarget target, int? index = null, CancellationToken cancellationToken = default)
    {
        var category = ResolveCategory(slot);
        Validate(target);
        var capacity = ItemDatabaseService.GetCapacity(category);
        CheckIndex(category, capacity, index);

        return await UpdateAsync(characterName, all =>
        {
            if (!all.TryGetValue(category, out var targets))
            {
                all[category] = targets = [];
            }

            var position = index ?? (capacity == 1 ? 0 : targets.Count);
            if (position >= capacity)
            {
                throw new GearTargetException(
                    $"'{category}' already has its maximum of {capacity} targets. Pass an index (0-{capacity - 1}) to replace one.");
            }

            if (position > targets.Count)
            {
                throw new GearTargetException(
                    $"'{category}' has {targets.Count} target(s), so index {position} would leave a gap. " +
                    $"Use index {targets.Count}, or omit index to append.");
            }

            target.UpdatedAt = DateTime.UtcNow;
            var rank = target.Priority > 0 ? target.Priority : int.MaxValue;
            if (position == targets.Count)
            {
                targets.Add(target);
            }
            else
            {
                rank = target.Priority > 0 ? target.Priority : targets[position].Priority;
                targets[position] = target;
            }

            MoveToRank(all, target, rank);
            return position;
        }, cancellationToken);
    }

    /// <summary>
    /// Moves one existing target to a rank; the ones at or below it move down. The index may be
    /// left out when the category has only one target. A null reason keeps the current one.
    /// </summary>
    public async Task<(int Index, CharacterTargets All)> SetPriorityAsync(
        string characterName, string slot, int priority, int? index = null, string? priorityReason = null,
        CancellationToken cancellationToken = default)
    {
        var category = ResolveCategory(slot);
        CheckIndex(category, ItemDatabaseService.GetCapacity(category), index);
        if (priority < 1)
        {
            throw new GearTargetException(PriorityRule(priority));
        }

        CheckLength(priorityReason ?? "");

        return await UpdateAsync(characterName, all =>
        {
            var targets = RequireTargets(all, category, index);
            if (index is null && targets.Count > 1)
            {
                throw new GearTargetException(
                    $"'{category}' has {targets.Count} targets. Pass an index (0-{targets.Count - 1}) to say which one to move.");
            }

            var target = targets[index ?? 0];
            target.PriorityReason = priorityReason ?? target.PriorityReason;
            target.UpdatedAt = DateTime.UtcNow;
            MoveToRank(all, target, priority);
            return index ?? 0;
        }, cancellationToken);
    }

    /// <summary>Removes one target, or the whole category without an index. Returns all that's left.</summary>
    public async Task<CharacterTargets> ClearAsync(
        string characterName, string slot, int? index = null, CancellationToken cancellationToken = default)
    {
        var category = ResolveCategory(slot);
        CheckIndex(category, ItemDatabaseService.GetCapacity(category), index);

        var (_, remaining) = await UpdateAsync(characterName, all =>
        {
            var targets = RequireTargets(all, category, index);
            if (index is { } position)
            {
                targets.RemoveAt(position);
            }
            else
            {
                targets.Clear();
            }

            if (targets.Count == 0)
            {
                all.Remove(category);
            }

            return 0;
        }, cancellationToken);
        return remaining;
    }

    /// <summary>
    /// The character with its targets merged in. The one code path behind both Export and the
    /// MCP server's get_equipment, so the two can't drift apart.
    /// </summary>
    public async Task<string> SerializeWithTargetsAsync(
        string characterName, CharacterEquipment character, CancellationToken cancellationToken = default)
    {
        var targets = await LoadAsync(characterName, cancellationToken);
        return ItemDatabaseService.Serialize(character, targets);
    }

    public static string PriorityRule(object given) =>
        $"priority {given} is not allowed. It must be a whole number from 1 (the user's next upgrade) up; " +
        "a number past the end of the ranking puts the target last.";

    /// <summary>The category's targets, with an error when it has none or none at that index.</summary>
    private static List<GearTarget> RequireTargets(Dictionary<string, List<GearTarget>> all, string category, int? index)
    {
        if (!all.TryGetValue(category, out var targets) || targets.Count == 0)
        {
            throw new GearTargetException(
                $"'{category}' has no targets. Valid categories: {string.Join(", ", ItemDatabaseService.Categories)}.");
        }

        return index >= targets.Count
            ? throw new GearTargetException(
                $"'{category}' has {targets.Count} target(s), so there is none at index {index}.")
            : targets;
    }

    /// <summary>Puts a target at a rank (past the end = last) and renumbers the others around it.</summary>
    private static void MoveToRank(Dictionary<string, List<GearTarget>> all, GearTarget target, int rank)
    {
        var ranking = all.Values.SelectMany(list => list)
            .Where(other => !ReferenceEquals(other, target))
            .OrderBy(other => other.Priority)
            .ToList();
        ranking.Insert(Math.Min(rank - 1, ranking.Count), target);
        Renumber(ranking);
    }

    /// <summary>
    /// Makes ranks contiguous and orders the categories by their best one. Unranked targets come
    /// after the ranked ones, in file order (LINQ's ordering is stable).
    /// </summary>
    private static Dictionary<string, List<GearTarget>> Normalize(Dictionary<string, List<GearTarget>> all)
    {
        Renumber(all.Values.SelectMany(list => list)
            .OrderBy(target => target.Priority > 0 ? target.Priority : int.MaxValue));
        return all
            .OrderBy(category => category.Value.Count == 0 ? int.MaxValue : category.Value.Min(target => target.Priority))
            .ToDictionary(category => category.Key, category => category.Value);
    }

    private static void Renumber(IEnumerable<GearTarget> ranking)
    {
        var rank = 0;
        foreach (var target in ranking.ToList())
        {
            target.Priority = ++rank;
        }
    }

    /// <summary>The whole read-modify-write runs under the gate, so concurrent calls can't lose updates.</summary>
    private async Task<(T Result, CharacterTargets All)> UpdateAsync<T>(
        string characterName, Func<Dictionary<string, List<GearTarget>>, T> change, CancellationToken cancellationToken)
    {
        var name = database.ResolveCharacterName(characterName)
            ?? throw new GearTargetException($"No saved character named '{characterName}'.");

        (T, CharacterTargets) updated;
        await FileGate.WaitAsync(cancellationToken);
        try
        {
            var file = await ReadAsync(name, cancellationToken);
            var result = change(file.Targets);
            file.Targets = Normalize(file.Targets);
            file.Character = name;
            file.LastUpdated = DateTime.UtcNow;

            Directory.CreateDirectory(targetsDirectory);
            var path = GetFilePath(name);
            var tempPath = path + ".tmp";
            await using (var stream = File.Create(tempPath))
            {
                await JsonSerializer.SerializeAsync(stream, file, SerializerOptions, cancellationToken);
            }

            File.Move(tempPath, path, overwrite: true);
            updated = (result, file);
        }
        finally
        {
            FileGate.Release();
        }

        Changed?.Invoke(name);
        return updated;
    }

    private async Task<CharacterTargets> ReadAsync(string name, CancellationToken cancellationToken)
    {
        var path = GetFilePath(name);
        if (!File.Exists(path))
        {
            return new CharacterTargets { Character = name };
        }

        await using var stream = File.OpenRead(path);
        var file = await JsonSerializer.DeserializeAsync<CharacterTargets>(stream, SerializerOptions, cancellationToken)
            ?? throw new JsonException("The file contains JSON null.");

        // RespectNullableAnnotations doesn't cover collection elements.
        if (file.Targets.Values.Any(list => list is null
                || list.Any(t => t is null || t.Affixes.Contains(null!) || t.Tempers.Contains(null!))))
        {
            throw new JsonException("A target, affix or temper is null.");
        }

        file.Targets = Normalize(file.Targets);
        return file;
    }

    private static string ResolveCategory(string slot)
    {
        var category = slot.Trim().ToLowerInvariant();
        return ItemDatabaseService.Categories.Contains(category)
            ? category
            : throw new GearTargetException(
                $"Unknown slot '{slot}'. Valid categories: {string.Join(", ", ItemDatabaseService.Categories)}.");
    }

    private static void CheckIndex(string category, int capacity, int? index)
    {
        if (index < 0 || index >= capacity)
        {
            throw new GearTargetException(
                $"Index {index} is out of range: '{category}' holds up to {capacity} target(s), so index must be " +
                (capacity == 1 ? "0 or omitted." : $"0-{capacity - 1}."));
        }
    }

    /// <summary>Checks the typed frame and the size caps, and puts rarity in its canonical casing.</summary>
    private static void Validate(GearTarget target)
    {
        target.Base.Rarity = Rarities.FirstOrDefault(r => r.Equals(target.Base.Rarity.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new GearTargetException(
                $"Unknown base.rarity '{target.Base.Rarity}'. Allowed values: {string.Join(", ", Rarities)}.");

        if (target.Affixes.Count > MaxListEntries || target.Tempers.Count > MaxListEntries)
        {
            throw new GearTargetException($"Too many entries: affixes and tempers hold at most {MaxListEntries} each.");
        }

        if (target.Priority < 0)
        {
            throw new GearTargetException(PriorityRule(target.Priority));
        }

        var texts = target.Affixes.Select(a => a.Text).Concat(target.Tempers).Concat(
            [target.Base.UniqueName, target.Base.ItemType, target.Masterwork, target.Power, target.Source, target.Notes,
             target.PriorityReason]);
        CheckLength(texts.ToArray());
    }

    private static void CheckLength(params string[] texts)
    {
        if (texts.Any(t => t.Length > MaxTextLength))
        {
            throw new GearTargetException($"Text too long: each field holds at most {MaxTextLength} characters.");
        }
    }

    private string GetFilePath(string resolvedName) => Path.Combine(targetsDirectory, $"{resolvedName}.json");
}
