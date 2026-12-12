namespace Diabolical.Models;

public class AppSettings
{
    public string VisionProvider { get; set; } = "Gemini";
    public GeminiSettings Gemini { get; set; } = new();
    public OllamaSettings Ollama { get; set; } = new();
    public GrokSettings Grok { get; set; } = new();
    public MistralSettings Mistral { get; set; } = new();
    public HotkeySettings Hotkey { get; set; } = new();
    public HotkeySettings QuickCopyHotkey { get; set; } = new();

    /// <summary>
    /// When true, skips the review/edit confirmation on scanned items and the
    /// "are you sure" prompt on equipment removal — actions apply immediately.
    /// </summary>
    public bool YoloMode { get; set; }

    /// <summary>In-app read-only MCP server. Missing block = defaults (off).</summary>
    public McpSettings Mcp { get; set; } = new();
}

public class McpSettings
{
    public bool Enabled { get; set; }
    public int Port { get; set; } = 47474;
}

public class GeminiSettings
{
    public string ApiKey { get; set; } = string.Empty;
    public string Model { get; set; } = "gemini-3.5-flash-lite";
}

public class OllamaSettings
{
    public string BaseUrl { get; set; } = "http://localhost:11434";
    public string Model { get; set; } = string.Empty;
}

public class GrokSettings
{
    public string ApiKey { get; set; } = string.Empty;
    public string Model { get; set; } = "grok-4.3";
}

public class MistralSettings
{
    public string ApiKey { get; set; } = string.Empty;
    public string Model { get; set; } = "mistral-small-latest";
}

public class HotkeySettings
{
    public string Modifiers { get; set; } = string.Empty;
    public string Key { get; set; } = string.Empty;
}
