using System.Net;
using Diabolical.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Diabolical.Services.Mcp;

/// <summary>
/// Hosts the read-only MCP server (Streamable HTTP, stateless) on a background Kestrel
/// instance at http://127.0.0.1:{port}/mcp. Never touches WPF: everything it reports goes
/// through the <c>status</c> callback, which the caller marshals to the UI thread.
/// </summary>
public sealed class McpServerHost : IAsyncDisposable
{
    public const string EndpointPath = "/mcp";

    private readonly int _port;
    private readonly string _dataDirectory;
    private readonly Action<string> _status;
    private WebApplication? _app;

    public McpServerHost(McpSettings settings, string dataDirectory, Action<string> status)
    {
        _port = settings.Port;
        _dataDirectory = dataDirectory;
        _status = status;
    }

    public string Url => $"http://127.0.0.1:{_port}{EndpointPath}";

    /// <summary>Starts the server. Failures (e.g. port in use) are reported, never thrown.</summary>
    public async Task StartAsync()
    {
        try
        {
            var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
            {
                ContentRootPath = AppContext.BaseDirectory,
            });

            builder.Logging.ClearProviders();

            // Loopback only, by design: no bind-address setting, no auth.
            builder.WebHost.ConfigureKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, _port));

            // Reject requests whose Host isn't loopback, so a web page using DNS rebinding
            // can't reach the server through a browser.
            builder.Services.AddHostFiltering(options =>
                options.AllowedHosts = ["127.0.0.1", "localhost", "[::1]"]);

            builder.Services.AddSingleton(new ItemDatabaseService(_dataDirectory));
            builder.Services.AddSingleton(new McpActivityLog(_status));
            builder.Services
                .AddMcpServer(options => options.ServerInfo = new() { Name = "diabolical", Version = "1.0.0" })
                .WithHttpTransport(options => options.Stateless = true)
                .WithTools<DiabolicalMcpTools>();

            var app = builder.Build();
            app.UseHostFiltering();
            app.MapMcp(EndpointPath);

            await app.StartAsync();
            _app = app;
            _status($"MCP server listening on {Url} (read-only).");
        }
        catch (Exception ex)
        {
            _status($"MCP server failed to start on port {_port}: {ex.Message} The rest of the app works as usual.");
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is null)
        {
            return;
        }

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await _app.StopAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
        }

        await _app.DisposeAsync();
        _app = null;
    }
}
