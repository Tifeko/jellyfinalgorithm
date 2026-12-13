using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;

namespace Jellyfin.Plugin.HomeAlgorithm.Engine;

/// <summary>
/// Knows which users watched each movie or series. Internal only: callers must go through
/// <see cref="Core.RowRules.RankPopular"/>, which hides titles watched by too few people.
/// </summary>
public class ServerPopularity
{
    // Reads every user's history, so it is refreshed far less often than a single home page.
    private static readonly TimeSpan CacheTime = TimeSpan.FromMinutes(60);

    private readonly ILibraryManager _libraryManager;
    private readonly IUserManager _userManager;
    private readonly object _lock = new();
    private (DateTime BuiltUtc, IReadOnlyDictionary<Guid, IReadOnlySet<Guid>> Viewers)? _cached;

    public ServerPopularity(ILibraryManager libraryManager, IUserManager userManager)
    {
        _libraryManager = libraryManager;
        _userManager = userManager;
    }

    public IReadOnlyDictionary<Guid, IReadOnlySet<Guid>> GetViewers()
    {
        lock (_lock)
        {
            if (_cached is { } c && DateTime.UtcNow - c.BuiltUtc < CacheTime)
            {
                return c.Viewers;
            }

            var viewers = Load();
            _cached = (DateTime.UtcNow, viewers);
            return viewers;
        }
    }

    private Dictionary<Guid, IReadOnlySet<Guid>> Load()
    {
        var viewers = new Dictionary<Guid, HashSet<Guid>>();
        foreach (var user in _userManager.GetUsers().ToList())
        {
            var played = _libraryManager.GetItemList(new InternalItemsQuery(user)
            {
                IncludeItemTypes = new[] { BaseItemKind.Movie, BaseItemKind.Episode },
                Recursive = true,
                IsPlayed = true,
                IsVirtualItem = false,
            });

            foreach (var id in played.Select(i => i is Episode ep ? ep.SeriesId : i.Id).Where(id => id != Guid.Empty))
            {
                if (!viewers.TryGetValue(id, out var set))
                {
                    viewers[id] = set = new HashSet<Guid>();
                }

                set.Add(user.Id);
            }
        }

        return viewers.ToDictionary(v => v.Key, v => (IReadOnlySet<Guid>)v.Value);
    }
}
