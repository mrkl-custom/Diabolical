using System.Text.Json;
using Diabolical.Models;

namespace Diabolical.Services;

/// <summary>
/// Shared markdown-fence-stripping and JSON-parsing logic for turning a vision provider's
/// raw text response into a ParsedItemExtraction. Used by both GeminiVisionService and
/// OllamaVisionService, whose response envelopes differ but whose extracted item JSON
/// (and failure modes) are identical.
/// </summary>
internal static class ExtractionJsonParser
{
    public static string StripMarkdownFences(string text)
    {
        var trimmed = text.Trim();
        if (!trimmed.StartsWith("```", StringComparison.Ordinal))
        {
            return trimmed;
        }

        var firstNewline = trimmed.IndexOf('\n');
        trimmed = firstNewline >= 0 ? trimmed[(firstNewline + 1)..] : trimmed[3..];

        var closingFenceIndex = trimmed.LastIndexOf("```", StringComparison.Ordinal);
        if (closingFenceIndex >= 0)
        {
            trimmed = trimmed[..closingFenceIndex];
        }

        return trimmed.Trim();
    }

    public static ItemExtractionResult ParseItemJson(string rawText, string providerName)
    {
        var itemJson = StripMarkdownFences(rawText);
        try
        {
            var item = JsonSerializer.Deserialize<ParsedItemExtraction>(itemJson);
            if (item is null)
            {
                return ItemExtractionResult.Fail($"{providerName}'s extracted item JSON deserialized to null.");
            }

            StripImprintedPrefixes(item);
            ClearHoradricGreaterAffix(item);
            return ItemExtractionResult.Ok(item);
        }
        catch (JsonException ex)
        {
            return ItemExtractionResult.Fail($"{providerName}'s extracted item was not valid JSON: {ex.Message}\nRaw text: {rawText}");
        }
    }

    /// <summary>
    /// A Horadric "+1 Set count to &lt;set&gt;" line can never be a Greater Affix, but weak
    /// models flag it (gold star bullet, colored text), so clear it here regardless.
    /// </summary>
    private static void ClearHoradricGreaterAffix(ParsedItemExtraction item)
    {
        foreach (var affix in item.Affixes)
        {
            if (affix.Text.Contains("Set count to", StringComparison.OrdinalIgnoreCase))
            {
                affix.GreaterAffix = false;
            }
        }
    }

    /// <summary>
    /// The prompt asks the model to strip a leading "Imprinted:" label from aspect text,
    /// but weaker models don't reliably obey — so enforce it here instead.
    /// </summary>
    private static void StripImprintedPrefixes(ParsedItemExtraction item)
    {
        const string prefix = "Imprinted:";
        for (var i = 0; i < item.SpecialEffects.Count; i++)
        {
            var effect = item.SpecialEffects[i].TrimStart();
            if (effect.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                item.SpecialEffects[i] = effect[prefix.Length..].TrimStart();
            }
        }
    }
}
