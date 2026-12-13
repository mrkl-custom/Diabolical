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
    /// Creates or replaces one target and returns its index and the category's targets. Without
    /// an index, a single-item category's target is replaced and a multi-item one is appended to.
    /// </summary>
    public async Task<(int Index, List<GearTarget> Targets)> SetAsync(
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
            if (position == targets.Count)
            {
                targets.Add(target);
            }
            else
            {
                targets[position] = target;
            }

            return (position, targets);
        }, cancellationToken);
    }

    /// <summary>Removes one target, or the whole category without an index. Returns what's left in it.</summary>
    public async Task<List<GearTarget>> ClearAsync(
        string characterName, string slot, int? index = null, CancellationToken cancellationToken = default)
    {
        var category = ResolveCategory(slot);
        CheckIndex(category, ItemDatabaseService.GetCapacity(category), index);

        return await UpdateAsync(characterName, all =>
        {
            if (!all.TryGetValue(category, out var targets) || targets.Count == 0)
            {
                throw new GearTargetException(
                    $"'{category}' has no targets to clear. Valid categories: {string.Join(", ", ItemDatabaseService.Categories)}.");
            }

            if (index >= targets.Count)
            {
                throw new GearTargetException(
                    $"'{category}' has {targets.Count} target(s), so there is none at index {index}.");
            }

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

            return targets;
        }, cancellationToken);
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

    /// <summary>The whole read-modify-write runs under the gate, so concurrent calls can't lose updates.</summary>
    private async Task<T> UpdateAsync<T>(
        string characterName, Func<Dictionary<string, List<GearTarget>>, T> change, CancellationToken cancellationToken)
    {
        var name = database.ResolveCharacterName(characterName)
            ?? throw new GearTargetException($"No saved character named '{characterName}'.");

        await FileGate.WaitAsync(cancellationToken);
        try
        {
            var file = await ReadAsync(name, cancellationToken);
            var result = change(file.Targets);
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
            return result;
        }
        finally
        {
            FileGate.Release();
        }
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

        var texts = target.Affixes.Select(a => a.Text).Concat(target.Tempers).Concat(
            [target.Base.UniqueName, target.Base.ItemType, target.Masterwork, target.Power, target.Source, target.Notes]);
        if (texts.Any(t => t.Length > MaxTextLength))
        {
            throw new GearTargetException($"Text too long: each field holds at most {MaxTextLength} characters.");
        }
    }

    private string GetFilePath(string resolvedName) => Path.Combine(targetsDirectory, $"{resolvedName}.json");
}
