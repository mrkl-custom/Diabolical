using System.Net;
using System.Net.Http;
using Diabolical.Models;
using Diabolical.Services;

namespace Diabolical.Tests;

public class OllamaVisionServiceTests
{
    private const string Prompt = "extract the item";

    private static OllamaVisionService CreateService(HttpStatusCode statusCode, string responseBody)
    {
        var handler = new FakeHttpMessageHandler(statusCode, responseBody);
        var httpClient = new HttpClient(handler);
        return new OllamaVisionService(httpClient, baseUrl: "http://localhost:11434", model: "qwen3-vl:8b", prompt: Prompt);
    }

    private static string WrapAsOllamaEnvelope(string innerText)
    {
        var escaped = innerText.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n");
        return $$"""
        {
          "model": "qwen3-vl:8b",
          "response": "{{escaped}}",
          "done": true
        }
        """;
    }

    [Fact]
    public async Task ExtractItemAsync_ValidJson_ReturnsParsedItem()
    {
        const string itemJson = """
            {"slot":"helm","name":"Rage of Harrogath","rarity":"Unique","quality":"Ancestral","itemPower":800,
             "affixes":[{"text":"+40% Fury Generation"}],"specialEffects":[],
             "transfigured":false,"modifiable":true}
            """;
        var service = CreateService(HttpStatusCode.OK, WrapAsOllamaEnvelope(itemJson));

        var result = await service.ExtractItemAsync(new byte[] { 1, 2, 3 });

        Assert.True(result.Success);
        Assert.NotNull(result.Item);
        Assert.Equal("helm", result.Item!.Slot);
        Assert.Equal("Rage of Harrogath", result.Item.Name);
        Assert.Equal(ItemRarity.Unique, result.Item.Rarity);
        Assert.Equal(ItemQuality.Ancestral, result.Item.Quality);
        Assert.Equal(800, result.Item.ItemPower);
        Assert.Single(result.Item.Affixes);
        Assert.Empty(result.Item.SpecialEffects);
        Assert.True(result.Item.Modifiable);
    }

    [Fact]
    public async Task ExtractItemAsync_MarkdownFencedJson_StripsFencesAndParses()
    {
        const string itemJson = """
            {"slot":"weapon","name":"Windforce","rarity":"Legendary","quality":"Normal","itemPower":750,
             "affixes":[],"specialEffects":["Aspect of Disobedience"],"transfigured":false,"modifiable":true}
            """;
        var fenced = $"```json\n{itemJson}\n```";
        var service = CreateService(HttpStatusCode.OK, WrapAsOllamaEnvelope(fenced));

        var result = await service.ExtractItemAsync(new byte[] { 1, 2, 3 });

        Assert.True(result.Success);
        Assert.Equal("Windforce", result.Item!.Name);
        Assert.Equal(ItemRarity.Legendary, result.Item.Rarity);
        Assert.Equal("Aspect of Disobedience", Assert.Single(result.Item.SpecialEffects));
    }

    [Fact]
    public async Task ExtractItemAsync_HttpErrorStatus_ReturnsFailureInsteadOfThrowing()
    {
        var service = CreateService(HttpStatusCode.BadRequest, """{ "error": "model not found" }""");

        var result = await service.ExtractItemAsync(new byte[] { 1, 2, 3 });

        Assert.False(result.Success);
        Assert.Null(result.Item);
        Assert.Contains("400", result.ErrorMessage);
    }

    [Fact]
    public async Task ExtractItemAsync_NonJsonBody_ReturnsFailureInsteadOfThrowing()
    {
        var service = CreateService(HttpStatusCode.OK, "this is not json at all");

        var result = await service.ExtractItemAsync(new byte[] { 1, 2, 3 });

        Assert.False(result.Success);
        Assert.NotNull(result.ErrorMessage);
    }

    [Fact]
    public async Task ExtractItemAsync_ExtractedTextIsNotJson_ReturnsFailureInsteadOfThrowing()
    {
        var service = CreateService(HttpStatusCode.OK, WrapAsOllamaEnvelope("Sorry, I can't read this image."));

        var result = await service.ExtractItemAsync(new byte[] { 1, 2, 3 });

        Assert.False(result.Success);
        Assert.NotNull(result.ErrorMessage);
    }

    [Fact]
    public async Task ExtractItemAsync_EmptyResponseField_ReturnsFailureInsteadOfThrowing()
    {
        var service = CreateService(HttpStatusCode.OK, """{ "model": "qwen3-vl:8b", "response": "", "done": true }""");

        var result = await service.ExtractItemAsync(new byte[] { 1, 2, 3 });

        Assert.False(result.Success);
        Assert.NotNull(result.ErrorMessage);
    }

    [Fact]
    public async Task ExtractItemAsync_Request_DisablesThinking()
    {
        var handler = new FakeHttpMessageHandler(HttpStatusCode.OK, WrapAsOllamaEnvelope("{}"));
        var service = new OllamaVisionService(new HttpClient(handler), "http://localhost:11434", "qwen3-vl:8b", Prompt);

        await service.ExtractItemAsync(new byte[] { 1, 2, 3 });

        Assert.Contains("\"think\":false", handler.LastRequestBody);
    }

    [Fact]
    public async Task ExtractItemAsync_EmptyResponse_ReportsDoneReasonAndThinking()
    {
        const string body = """
            {"model":"qwen3-vl:8b","response":"","thinking":"Looking at the tooltip, the first line is...","done":true,"done_reason":"length"}
            """;
        var service = CreateService(HttpStatusCode.OK, body);

        var result = await service.ExtractItemAsync(new byte[] { 1, 2, 3 });

        Assert.False(result.Success);
        Assert.Contains("done_reason: length", result.ErrorMessage);
        Assert.Contains("token/context limit", result.ErrorMessage);
        Assert.Contains("Looking at the tooltip, the first line is...", result.ErrorMessage);
    }

    [Fact]
    public void DescribeEmptyResponse_LongThinking_IsTruncated()
    {
        var envelope = new OllamaGenerateResponse { Thinking = new string('x', 2000), DoneReason = "stop" };

        var message = OllamaVisionService.DescribeEmptyResponse(envelope);

        Assert.Contains("done_reason: stop", message);
        Assert.Contains("(2000 chars total)", message);
        Assert.True(message.Length < 700);
    }

    [Fact]
    public void DescribeEmptyResponse_NoThinkingOrReason_SaysSo()
    {
        var message = OllamaVisionService.DescribeEmptyResponse(new OllamaGenerateResponse());

        Assert.Contains("done_reason: (none)", message);
        Assert.Contains("Thinking: (none)", message);
    }
}
