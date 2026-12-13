using System;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Hosting;

namespace Jellyfin.Plugin.HomeAlgorithm.Engine;

/// <summary>
/// Drops a user's cached home page as soon as they watch, finish or favourite something,
/// and everyone's when the library changes or the admin saves new settings.
/// </summary>
public sealed class CacheInvalidator : IHostedService
{
    private readonly IUserDataManager _userDataManager;
    private readonly ILibraryManager _libraryManager;
    private readonly SectionService _sections;

    public CacheInvalidator(IUserDataManager userDataManager, ILibraryManager libraryManager, SectionService sections)
    {
        _userDataManager = userDataManager;
        _libraryManager = libraryManager;
        _sections = sections;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _userDataManager.UserDataSaved += OnUserDataSaved;
        _libraryManager.ItemAdded += OnLibraryChanged;
        _libraryManager.ItemRemoved += OnLibraryChanged;
        if (Plugin.Instance is { } plugin)
        {
            plugin.ConfigurationSaved += OnConfigSaved;
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _userDataManager.UserDataSaved -= OnUserDataSaved;
        _libraryManager.ItemAdded -= OnLibraryChanged;
        _libraryManager.ItemRemoved -= OnLibraryChanged;
        if (Plugin.Instance is { } plugin)
        {
            plugin.ConfigurationSaved -= OnConfigSaved;
        }

        return Task.CompletedTask;
    }

    private void OnUserDataSaved(object? sender, UserDataSaveEventArgs e) => _sections.Invalidate(e.UserId);

    private void OnLibraryChanged(object? sender, ItemChangeEventArgs e) => _sections.InvalidateAll();

    private void OnConfigSaved(object? sender, EventArgs e) => _sections.InvalidateAll();
}
