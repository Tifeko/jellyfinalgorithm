using System;
using System.Collections.Generic;
using System.Globalization;
using Jellyfin.Plugin.HomeAlgorithm.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.HomeAlgorithm;

/// <summary>
/// Home Algorithm: replaces the Jellyfin home page with rows personalised from watch history.
/// </summary>
public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    public static readonly Guid PluginId = Guid.Parse("c31dcff3-91dc-4bbc-b084-eb37d7cef40e");

    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
    }

    /// <summary>Gets raised after the admin saves the configuration.</summary>
    public event EventHandler? ConfigurationSaved;

    public static Plugin? Instance { get; private set; }

    public override string Name => "Home Algorithm";

    public override Guid Id => PluginId;

    public override string Description => "Replaces the home page with recommendations based on what you've watched.";

    public IEnumerable<PluginPageInfo> GetPages()
    {
        return new[]
        {
            new PluginPageInfo
            {
                Name = Name,
                EmbeddedResourcePath = string.Format(CultureInfo.InvariantCulture, "{0}.Configuration.configPage.html", GetType().Namespace),
            },
        };
    }

    public override void UpdateConfiguration(BasePluginConfiguration configuration)
    {
        base.UpdateConfiguration(configuration);
        ConfigurationSaved?.Invoke(this, EventArgs.Empty);
    }
}
