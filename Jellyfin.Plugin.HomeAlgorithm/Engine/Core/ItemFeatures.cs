using System;
using System.Collections.Generic;

namespace Jellyfin.Plugin.HomeAlgorithm.Engine.Core;

/// <summary>
/// The content features of one library item that the algorithm reasons about.
/// Pure data, with no Jellyfin types, so it can be unit tested in isolation.
/// </summary>
public sealed class ItemFeatures
{
    public ItemFeatures(Guid id)
    {
        Id = id;
    }

    public Guid Id { get; }

    public IReadOnlyCollection<string> Genres { get; init; } = Array.Empty<string>();

    /// <summary>Gets the people keys, prefixed by role, e.g. "actor:Keanu Reeves" or "director:Denis Villeneuve".</summary>
    public IReadOnlyCollection<string> People { get; init; } = Array.Empty<string>();

    public IReadOnlyCollection<string> Studios { get; init; } = Array.Empty<string>();

    public IReadOnlyCollection<string> Tags { get; init; } = Array.Empty<string>();

    /// <summary>Gets the decade the item was produced in (e.g. 1990), if known.</summary>
    public int? Decade { get; init; }

    /// <summary>Gets the community rating on a 0–10 scale, if known.</summary>
    public float? CommunityRating { get; init; }

    /// <summary>Gets the first genre, used for row diversity.</summary>
    public string? PrimaryGenre
    {
        get
        {
            foreach (var g in Genres)
            {
                return g;
            }

            return null;
        }
    }

    public static string DecadeKey(int decade) => decade.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>
/// A title the user has (partly) watched, used to build their taste profile.
/// </summary>
public sealed class WatchedItem
{
    public WatchedItem(ItemFeatures features)
    {
        Features = features;
    }

    public ItemFeatures Features { get; }

    /// <summary>Gets how much of the title was watched, 0–1.</summary>
    public double Completion { get; init; } = 1;

    public DateTime LastPlayedUtc { get; init; }

    public bool IsFavorite { get; init; }

    public int PlayCount { get; init; } = 1;
}
