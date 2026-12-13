using System;
using System.Collections.Generic;
using System.Linq;

namespace Jellyfin.Plugin.HomeAlgorithm.Engine.Core;

/// <summary>
/// One user's taste: for each feature dimension, a normalised weight per value (each dimension sums to 1).
/// </summary>
public sealed class TasteProfile
{
    public Dictionary<string, double> Genres { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, double> People { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, double> Studios { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, double> Tags { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, double> Decades { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets or sets the number of watched titles the profile was built from.</summary>
    public int ItemCount { get; set; }

    public DateTime BuiltAtUtc { get; set; }

    public bool IsEmpty => ItemCount == 0;
}

/// <summary>
/// Builds a <see cref="TasteProfile"/> from watch history.
/// </summary>
public static class TasteProfileCalculator
{
    /// <summary>
    /// The weight one watched title contributes:
    /// completion × recency decay × favourite boost × rewatch bonus.
    /// </summary>
    public static double ItemWeight(WatchedItem item, DateTime nowUtc, double halfLifeDays)
    {
        var completion = Math.Clamp(item.Completion, 0, 1);
        var ageDays = Math.Max(0, (nowUtc - item.LastPlayedUtc).TotalDays);
        var decay = halfLifeDays > 0 ? Math.Pow(0.5, ageDays / halfLifeDays) : 1;
        var favorite = item.IsFavorite ? 2.0 : 1.0;
        var rewatch = 1 + (0.25 * Math.Clamp(item.PlayCount - 1, 0, 4));
        return completion * decay * favorite * rewatch;
    }

    public static TasteProfile Build(IEnumerable<WatchedItem> history, DateTime nowUtc, double halfLifeDays)
    {
        var profile = new TasteProfile { BuiltAtUtc = nowUtc };
        foreach (var item in history)
        {
            var w = ItemWeight(item, nowUtc, halfLifeDays);
            if (w <= 0)
            {
                continue;
            }

            profile.ItemCount++;
            var f = item.Features;
            AddAll(profile.Genres, f.Genres, w);
            AddAll(profile.People, f.People, w);
            AddAll(profile.Studios, f.Studios, w);
            AddAll(profile.Tags, f.Tags, w);
            if (f.Decade is int d)
            {
                Add(profile.Decades, ItemFeatures.DecadeKey(d), w);
            }
        }

        Normalize(profile.Genres);
        Normalize(profile.People);
        Normalize(profile.Studios);
        Normalize(profile.Tags);
        Normalize(profile.Decades);
        return profile;
    }

    private static void AddAll(Dictionary<string, double> dim, IEnumerable<string> keys, double w)
    {
        foreach (var k in keys.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            Add(dim, k, w);
        }
    }

    private static void Add(Dictionary<string, double> dim, string key, double w)
    {
        dim.TryGetValue(key, out var cur);
        dim[key] = cur + w;
    }

    private static void Normalize(Dictionary<string, double> dim)
    {
        var sum = dim.Values.Sum();
        if (sum <= 0)
        {
            return;
        }

        foreach (var k in dim.Keys.ToList())
        {
            dim[k] /= sum;
        }
    }
}
