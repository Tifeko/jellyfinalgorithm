using System;
using System.Collections.Generic;
using System.Linq;

namespace Jellyfin.Plugin.HomeAlgorithm.Engine.Core;

/// <summary>
/// Pure rules deciding which rows exist and what belongs in them.
/// </summary>
public static class RowRules
{
    /// <summary>Community rating from which a title counts as well rated.</summary>
    public const float GoodRating = 7f;

    /// <summary>Other users who must have watched a title before it may appear as popular.</summary>
    public const int MinOtherViewers = 2;

    /// <summary>Titles needed for a "More from" row; few people have more in one library.</summary>
    public const int MinPersonItems = 3;

    private const int WatchAgainRestDays = 30;
    private const int WatchAgainLongAgoDays = 180;

    /// <summary>Halves a score for every row the title was already shown in.</summary>
    public static double WithRepeatPenalty(double score, int timesShown)
        => score * Math.Pow(0.5, Math.Max(0, timesShown));

    /// <summary>
    /// Picks the genres that say most about the user: profile weight × rarity, so "Drama" does not always win.
    /// Only genres with at least <paramref name="minItems"/> candidates qualify.
    /// </summary>
    public static IReadOnlyList<string> PickGenres(
        TasteProfile profile,
        IReadOnlyCollection<ItemFeatures> candidates,
        FeatureRarity rarity,
        int count,
        int minItems)
    {
        return profile.Genres
            .Where(g => candidates.Count(c => c.Genres.Contains(g.Key, StringComparer.OrdinalIgnoreCase)) >= minItems)
            .OrderByDescending(g => g.Value * rarity.Idf(g.Key))
            .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Take(Math.Max(0, count))
            .Select(g => g.Key)
            .ToList();
    }

    /// <summary>
    /// Picks directors and actors who appear in at least two watched titles and have enough unwatched ones.
    /// </summary>
    public static IReadOnlyList<string> PickPeople(
        TasteProfile profile,
        IReadOnlyCollection<ItemFeatures> watched,
        IReadOnlyCollection<ItemFeatures> candidates,
        int count)
    {
        var watchedCounts = CountPeople(watched);
        var candidateCounts = CountPeople(candidates);
        var weights = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, weight) in profile.People)
        {
            if (PersonName(key) is string name)
            {
                weights[name] = weights.GetValueOrDefault(name) + weight;
            }
        }

        return weights
            .Where(p => watchedCounts.GetValueOrDefault(p.Key) >= 2 && candidateCounts.GetValueOrDefault(p.Key) >= MinPersonItems)
            .OrderByDescending(p => p.Value)
            .ThenBy(p => p.Key, StringComparer.OrdinalIgnoreCase)
            .Take(Math.Max(0, count))
            .Select(p => p.Key)
            .ToList();
    }

    public static bool HasPerson(ItemFeatures item, string name)
        => item.People.Any(k => string.Equals(PersonName(k), name, StringComparison.OrdinalIgnoreCase));

    public static bool IsHiddenGem(ItemFeatures item, DateTime addedUtc, DateTime nowUtc, int minAgeDays)
        => item.CommunityRating >= GoodRating && addedUtc <= nowUtc.AddDays(-Math.Max(0, minAgeDays));

    /// <summary>Well rated, with known genres, none of which are among the user's three strongest.</summary>
    public static bool IsSomethingDifferent(ItemFeatures item, TasteProfile profile)
    {
        if (item.Genres.Count == 0 || !(item.CommunityRating >= GoodRating))
        {
            return false;
        }

        var usual = profile.Genres.OrderByDescending(g => g.Value).Take(3).Select(g => g.Key);
        return !usual.Intersect(item.Genres, StringComparer.OrdinalIgnoreCase).Any();
    }

    public static bool IsShort(long? runtimeTicks, int maxMinutes)
        => runtimeTicks is long t && t > 0 && t <= TimeSpan.FromMinutes(maxMinutes).Ticks;

    /// <summary>A finished title worth revisiting: loved, rewatched, or not seen for a long time.</summary>
    public static bool IsWatchAgain(DateTime lastPlayedUtc, bool favorite, bool rewatched, DateTime nowUtc)
    {
        var days = (nowUtc - lastPlayedUtc).TotalDays;
        return days >= WatchAgainRestDays && (favorite || rewatched || days >= WatchAgainLongAgoDays);
    }

    /// <summary>
    /// Ranks titles by how many users other than <paramref name="self"/> watched them, dropping any below
    /// <see cref="MinOtherViewers"/> so the row never exposes one person's history.
    /// </summary>
    public static IReadOnlyList<Guid> RankPopular(IReadOnlyDictionary<Guid, IReadOnlySet<Guid>> viewersByItem, Guid self)
    {
        return viewersByItem
            .Select(x => (Id: x.Key, Others: x.Value.Count - (x.Value.Contains(self) ? 1 : 0)))
            .Where(x => x.Others >= MinOtherViewers)
            .OrderByDescending(x => x.Others)
            .ThenBy(x => x.Id)
            .Select(x => x.Id)
            .ToList();
    }

    private static Dictionary<string, int> CountPeople(IEnumerable<ItemFeatures> items)
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            // Someone who both directs and acts still counts once per title.
            foreach (var name in item.People.Select(PersonName).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
            {
                counts[name] = counts.GetValueOrDefault(name) + 1;
            }
        }

        return counts;
    }

    /// <summary>Gets the name from an "actor:" or "director:" key; null for other roles.</summary>
    private static string? PersonName(string key)
    {
        var i = key.IndexOf(':', StringComparison.Ordinal);
        return i > 0 && key[..i] is "actor" or "director" ? key[(i + 1)..] : null;
    }
}
