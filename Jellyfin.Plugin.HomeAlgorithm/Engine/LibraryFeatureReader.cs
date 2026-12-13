using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.HomeAlgorithm.Engine.Core;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;

namespace Jellyfin.Plugin.HomeAlgorithm.Engine;

/// <summary>
/// Turns Jellyfin <see cref="BaseItem"/>s into <see cref="ItemFeatures"/>, caching the result per item
/// until its metadata changes.
/// </summary>
public class LibraryFeatureReader
{
    private const int MaxActorsPerItem = 6;

    private readonly ILibraryManager _libraryManager;
    private readonly ConcurrentDictionary<Guid, (DateTime Stamp, ItemFeatures Features)> _cache = new();

    public LibraryFeatureReader(ILibraryManager libraryManager)
    {
        _libraryManager = libraryManager;
    }

    public IReadOnlyDictionary<Guid, ItemFeatures> GetFeatures(IReadOnlyList<BaseItem> items)
    {
        var result = new Dictionary<Guid, ItemFeatures>(items.Count);
        var missing = new List<BaseItem>();
        foreach (var item in items)
        {
            if (_cache.TryGetValue(item.Id, out var hit) && hit.Stamp == item.DateLastSaved)
            {
                result[item.Id] = hit.Features;
            }
            else
            {
                missing.Add(item);
            }
        }

        if (missing.Count == 0)
        {
            return result;
        }

        // One query for everyone's people, instead of one per item.
        var people = new Dictionary<Guid, List<string>>();
        foreach (var chunk in missing.Chunk(500))
        {
            foreach (var (itemId, persons) in _libraryManager.GetPeopleByItems(chunk.Select(i => i.Id).ToArray()))
            {
                people[itemId] = PeopleKeys(persons);
            }
        }

        foreach (var item in missing)
        {
            var features = new ItemFeatures(item.Id)
            {
                Genres = Clean(item.Genres),
                Studios = Clean(item.Studios),
                Tags = Clean(item.Tags),
                People = people.TryGetValue(item.Id, out var p) ? p : (IReadOnlyCollection<string>)Array.Empty<string>(),
                Decade = item.ProductionYear is int y && y > 1800 ? y / 10 * 10 : null,
                CommunityRating = item.CommunityRating,
            };
            _cache[item.Id] = (item.DateLastSaved, features);
            result[item.Id] = features;
        }

        return result;
    }

    /// <summary>Drops blank and duplicate values; metadata sometimes contains empty strings.</summary>
    private static string[] Clean(string[]? values)
        => values is null
            ? Array.Empty<string>()
            : values
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .Select(v => v.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

    private static List<string> PeopleKeys(IEnumerable<PersonInfo> persons)
    {
        var list = new List<string>();
        var actors = 0;
        foreach (var person in persons.OrderBy(p => p.SortOrder ?? int.MaxValue))
        {
            if (string.IsNullOrWhiteSpace(person.Name))
            {
                continue;
            }

            switch (person.Type)
            {
                case PersonKind.Actor or PersonKind.GuestStar when actors < MaxActorsPerItem:
                    actors++;
                    list.Add("actor:" + person.Name);
                    break;
                case PersonKind.Director:
                    list.Add("director:" + person.Name);
                    break;
                case PersonKind.Writer:
                    list.Add("writer:" + person.Name);
                    break;
            }
        }

        return list;
    }
}
