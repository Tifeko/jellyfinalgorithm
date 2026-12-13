using System;
using System.IO;
using MediaBrowser.Controller.Configuration;

namespace Jellyfin.Plugin.HomeAlgorithm.Injection;

/// <summary>
/// Adds the Home Algorithm script tag to jellyfin-web's index.html.
/// </summary>
public class IndexHtmlInjector
{
    /// <summary>Marks injected markup so it is never added twice and can be removed again.</summary>
    public const string Marker = "<!-- home-algorithm -->";

    // Relative to /web/, so it works behind any base URL.
    private const string Tag = Marker + "<script defer src=\"../HomeAlgorithm/ClientScript\"></script>";

    private readonly IServerConfigurationManager _config;
    private readonly object _lock = new();
    private (DateTime Stamp, string Html)? _cached;

    public IndexHtmlInjector(IServerConfigurationManager config)
    {
        _config = config;
    }

    public string IndexPath => Path.Combine(_config.ApplicationPaths.WebPath, "index.html");

    public static string Inject(string html)
    {
        if (html.Contains(Marker, StringComparison.Ordinal))
        {
            return html;
        }

        var head = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
        return head >= 0 ? html.Insert(head, Tag) : html + Tag;
    }

    public static string Remove(string html) => html.Replace(Tag, string.Empty, StringComparison.Ordinal);

    /// <summary>Gets index.html with the script added, or null if the web client is not installed.</summary>
    public string? GetInjectedIndex()
    {
        var path = IndexPath;
        if (!File.Exists(path))
        {
            return null;
        }

        var stamp = File.GetLastWriteTimeUtc(path);
        lock (_lock)
        {
            if (_cached is { } c && c.Stamp == stamp)
            {
                return c.Html;
            }

            var html = Inject(File.ReadAllText(path));
            _cached = (stamp, html);
            return html;
        }
    }
}
