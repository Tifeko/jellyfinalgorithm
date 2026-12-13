using Jellyfin.Plugin.HomeAlgorithm.Engine;
using Jellyfin.Plugin.HomeAlgorithm.Injection;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.HomeAlgorithm;

/// <summary>
/// Registers the plugin's services with Jellyfin's DI container.
/// </summary>
public class PluginServiceRegistrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton<LibraryFeatureReader>();
        serviceCollection.AddSingleton<ServerPopularity>();
        serviceCollection.AddSingleton<SectionService>();
        serviceCollection.AddSingleton<IndexHtmlInjector>();

        // Serves index.html with our <script> tag added, without touching files on disk.
        serviceCollection.AddTransient<IStartupFilter, IndexInjectionStartupFilter>();

        // Optional on-disk patch + cache invalidation on watch activity.
        serviceCollection.AddHostedService<IndexFilePatcher>();
        serviceCollection.AddHostedService<CacheInvalidator>();
    }
}
