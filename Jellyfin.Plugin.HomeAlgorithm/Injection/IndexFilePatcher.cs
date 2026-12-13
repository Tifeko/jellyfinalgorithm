using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.HomeAlgorithm.Injection;

/// <summary>
/// Optional fallback: writes the script tag into index.html on disk (and removes it when turned off).
/// Off by default; the middleware is enough unless something serves the web client from disk directly.
/// </summary>
public sealed class IndexFilePatcher : IHostedService
{
    private readonly IndexHtmlInjector _injector;
    private readonly ILogger<IndexFilePatcher> _logger;

    public IndexFilePatcher(IndexHtmlInjector injector, ILogger<IndexFilePatcher> logger)
    {
        _injector = injector;
        _logger = logger;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        Apply();
        if (Plugin.Instance is { } plugin)
        {
            plugin.ConfigurationSaved += OnConfigSaved;
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        if (Plugin.Instance is { } plugin)
        {
            plugin.ConfigurationSaved -= OnConfigSaved;
        }

        return Task.CompletedTask;
    }

    private void OnConfigSaved(object? sender, EventArgs e) => Apply();

    private void Apply()
    {
        var cfg = Plugin.Instance?.Configuration;
        var path = _injector.IndexPath;
        if (cfg is null || !File.Exists(path))
        {
            return;
        }

        try
        {
            var html = File.ReadAllText(path);
            var want = cfg.PatchIndexFileOnDisk && cfg.InjectClientScript;
            var updated = want ? IndexHtmlInjector.Inject(html) : IndexHtmlInjector.Remove(html);
            if (!string.Equals(updated, html, StringComparison.Ordinal))
            {
                File.WriteAllText(path, updated);
                _logger.LogInformation("{Action} Home Algorithm script in {Path}", want ? "Added" : "Removed", path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not update {Path}; the in-memory injection still works", path);
        }
    }
}
