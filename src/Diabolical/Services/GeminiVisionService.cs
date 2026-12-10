using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using Diabolical.Models;

namespace Diabolical.Services;

/// <summary>
/// Sends a cropped item-tooltip screenshot to a configured Gemini Flash model and parses the
/// strict-JSON response into a ParsedItemExtraction. No SDK — direct REST call per CLAUDE.md.
/// </summary>
public class GeminiVisionService : IVisionService
{
    private const string ApiBaseUrl = "https://generativelanguage.googleapis.com/v1beta/models";

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private readonly HttpClient _httpClient;
    private readonly string _apiKey;
    private readonly string _model;
    private readonly string _prompt;

    public GeminiVisionService(HttpClient httpClient, GeminiSettings settings, string prompt)
        : this(httpClient, settings.ApiKey, settings.Model, prompt)
    {
    }

    public GeminiVisionService(HttpClient httpClient, string apiKey, string model, string prompt)
    {
        _httpClient = httpClient;
        _apiKey = apiKey;
        _model = model;
        _prompt = prompt;
    }

    public async Task<ItemExtractionResult> ExtractItemAsync(
        byte[] imageBytes,
        string mimeType = "image/png",
        CancellationToken cancellationToken = default)
    {
        var request = new GeminiGenerateContentRequest
        {
            Contents = new List<GeminiContent>
            {
                new()
                {
                    Parts = new List<GeminiPart>
                    {
                        new() { Text = _prompt },
                        new() { InlineData = new GeminiInlineData { MimeType = mimeType, Data = Convert.ToBase64String(imageBytes) } }
                    }
                }
            }
        };

        HttpResponseMessage response;
        try
        {
            var requestUrl = $"{ApiBaseUrl}/{_model}:generateContent";
            using var requestMessage = new HttpRequestMessage(HttpMethod.Post, requestUrl)
            {
                Content = JsonContent.Create(request, options: JsonOptions)
            };
            requestMessage.Headers.Add("x-goog-api-key", _apiKey);
            response = await _httpClient.SendAsync(requestMessage, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return ItemExtractionResult.Fail($"Request to Gemini failed: {ex.Message}");
        }

        using (response)
        {
            var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                return ItemExtractionResult.Fail($"Gemini returned {(int)response.StatusCode} {response.ReasonPhrase}: {responseBody}");
            }

            string? rawText;
            try
            {
                var envelope = JsonSerializer.Deserialize<GeminiGenerateContentResponse>(responseBody, JsonOptions);
                rawText = envelope?.Candidates?.FirstOrDefault()?.Content?.Parts?.FirstOrDefault(p => p.Text is not null)?.Text;
            }
            catch (JsonException ex)
            {
                return ItemExtractionResult.Fail($"Gemini response envelope was not valid JSON: {ex.Message}");
            }

            if (string.IsNullOrWhiteSpace(rawText))
            {
                return ItemExtractionResult.Fail("Gemini response contained no text content.");
            }

            return ExtractionJsonParser.ParseItemJson(rawText, "Gemini");
        }
    }

    public async Task<VisionAvailabilityResult> CheckAvailabilityAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_apiKey))
        {
            return new VisionAvailabilityResult(false, "No Gemini API key configured.");
        }

        try
        {
            using var requestMessage = new HttpRequestMessage(HttpMethod.Get, ApiBaseUrl);
            requestMessage.Headers.Add("x-goog-api-key", _apiKey);
            using var response = await _httpClient.SendAsync(requestMessage, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                return new VisionAvailabilityResult(true);
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            return new VisionAvailabilityResult(false, $"Gemini returned {(int)response.StatusCode} {response.ReasonPhrase}: {body}");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return new VisionAvailabilityResult(false, $"Request to Gemini failed: {ex.Message}");
        }
    }
}
