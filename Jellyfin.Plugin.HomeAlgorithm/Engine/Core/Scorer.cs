using System;
using System.Collections.Generic;
using System.Linq;

namespace Jellyfin.Plugin.HomeAlgorithm.Engine.Core;

/// <summary>
/// How much each feature dimension counts. Values are relative; they are normalised when scoring.
/// </summary>
public sealed class ScoringWeights
{
    public double Genre { get; init; } = 0.35;

    public double People { get; init; } = 0.25;

    public double Tag { get; init; } = 0.15;

    public double Studio { get; init; } = 0.10;

    public double Decade { get; init; } = 0.05;

    public double Rating { get; init; } = 0.10;

    public double Total => Genre + People + Tag + Studio + Decade + Rating;
}

/// <summary>
/// A candidate with its score, ready for ranking.
/// </summary>
public readonly record struct ScoredItem(ItemFeatures Features, double Score);

/// <summary>
/// Pure scoring functions. All scores are in the range 0–1.
/// </summary>
public static class Scorer
{
    /// <summary>Rating assumed when an item has no community rating.</summary>
    public const float DefaultRating = 6f;

    /// <summary>
    /// How well a candidate fits the user's taste profile.
    /// Each dimension yields "the fraction of the best achievable match": the summed profile weight of the
    /// candidate's values divided by the summed weight of the profile's top-N values (N = candidate's value count).
    /// This keeps dimensions comparable no matter how many values an item has.
    /// </summary>
    public static double Score(TasteProfile profile, ItemFeatures item, ScoringWeights w)
    {
        if (w.Total <= 0)
        {
            return 0;
        }

        var total =
            (w.Genre * DimensionMatch(profile.Genres, item.Genres))
            + (w.People * DimensionMatch(profile.People, item.People))
            + (w.Tag * DimensionMatch(profile.Tags, item.Tags))
            + (w.Studio * DimensionMatch(profile.Studios, item.Studios))
            + (w.Decade * (item.Decade is int d ? DimensionMatch(profile.Decades, new[] { ItemFeatures.DecadeKey(d) }) : 0))
            + (w.Rating * RatingScore(item.CommunityRating));
        return total / w.Total;
    }

    public static double RatingScore(float? rating) => Math.Clamp((rating ?? DefaultRating) / 10.0, 0, 1);

    public static double DimensionMatch(IReadOnlyDictionary<string, double> profileDim, IReadOnlyCollection<string> values)
    {
        if (values.Count == 0 || profileDim.Count == 0)
        {
            return 0;
        }

        double got = 0;
        foreach (var v in values.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (profileDim.TryGetValue(v, out var weight))
            {
                got += weight;
            }
        }

        if (got <= 0)
        {
            return 0;
        }

        var best = profileDim.Values.OrderByDescending(x => x).Take(values.Count).Sum();
        return best <= 0 ? 0 : Math.Clamp(got / best, 0, 1);
    }

    /// <summary>
    /// How similar two items are, ignoring the user. Per dimension: cosine similarity over the values both items
    /// have, where each value is weighted by its rarity (IDF) if <paramref name="rarity"/> is given — sharing
    /// "Cyberpunk" says much more than sharing "Drama". Decade: 1 if equal. Rating weight is not used.
    /// </summary>
    public static double Similarity(ItemFeatures a, ItemFeatures b, ScoringWeights w, FeatureRarity? rarity = null)
    {
        var denom = w.Genre + w.People + w.Tag + w.Studio + w.Decade;
        if (denom <= 0)
        {
            return 0;
        }

        var total =
            (w.Genre * Cosine(a.Genres, b.Genres, rarity))
            + (w.People * Cosine(a.People, b.People, rarity))
            + (w.Tag * Cosine(a.Tags, b.Tags, rarity))
            + (w.Studio * Cosine(a.Studios, b.Studios, rarity))
            + (w.Decade * (a.Decade is int da && b.Decade is int db && da == db ? 1 : 0));
        return total / denom;
    }

    /// <summary>Cosine similarity of two value sets, optionally IDF-weighted.</summary>
    public static double Cosine(IReadOnlyCollection<string> a, IReadOnlyCollection<string> b, FeatureRarity? rarity = null)
    {
        if (a.Count == 0 || b.Count == 0)
        {
            return 0;
        }

        var setA = new HashSet<string>(a, StringComparer.OrdinalIgnoreCase);
        var setB = new HashSet<string>(b, StringComparer.OrdinalIgnoreCase);
        double Sq(string v)
        {
            var x = rarity?.Idf(v) ?? 1.0;
            return x * x;
        }

        double shared = 0, normA = 0, normB = 0;
        foreach (var v in setA)
        {
            var sq = Sq(v);
            normA += sq;
            if (setB.Contains(v))
            {
                shared += sq;
            }
        }

        foreach (var v in setB)
        {
            normB += Sq(v);
        }

        return normA <= 0 || normB <= 0 ? 0 : shared / Math.Sqrt(normA * normB);
    }

    /// <summary>
    /// Greedy ranking with a diversity penalty: each time an item is picked, other candidates sharing its primary
    /// genre are multiplied by (1 - penalty) for the next pick. Keeps one genre from filling a whole row.
    /// </summary>
    public static IReadOnlyList<ScoredItem> RankDiverse(IEnumerable<ScoredItem> candidates, int count, double penalty)
    {
        if (count <= 0)
        {
            return Array.Empty<ScoredItem>();
        }

        penalty = Math.Clamp(penalty, 0, 1);

        // Only the strongest candidates can make it into the row; bound the work.
        var pool = candidates
            .OrderByDescending(c => c.Score)
            .Take(Math.Max(count * 10, 200))
            .ToList();

        var picked = new List<ScoredItem>(Math.Min(count, pool.Count));
        var genreCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var used = new bool[pool.Count];

        while (picked.Count < count)
        {
            var bestIdx = -1;
            var bestAdj = double.NegativeInfinity;
            for (var i = 0; i < pool.Count; i++)
            {
                if (used[i])
                {
                    continue;
                }

                var g = pool[i].Features.PrimaryGenre;
                var n = g is null ? 0 : genreCounts.GetValueOrDefault(g);
                var adj = pool[i].Score * Math.Pow(1 - penalty, n);
                if (adj > bestAdj)
                {
                    bestAdj = adj;
                    bestIdx = i;
                }
            }

            if (bestIdx < 0)
            {
                break;
            }

            used[bestIdx] = true;
            picked.Add(pool[bestIdx]);
            var pg = pool[bestIdx].Features.PrimaryGenre;
            if (pg is not null)
            {
                genreCounts[pg] = genreCounts.GetValueOrDefault(pg) + 1;
            }
        }

        return picked;
    }
}

/// <summary>
/// How rare each feature value is across a set of items (inverse document frequency).
/// Keys are shared across dimensions; people are already prefixed ("actor:..."), so collisions are unlikely
/// and harmless.
/// </summary>
public sealed class FeatureRarity
{
    private readonly Dictionary<string, int> _docFreq = new(StringComparer.OrdinalIgnoreCase);
    private int _docs;

    public static FeatureRarity From(IEnumerable<ItemFeatures> items)
    {
        var r = new FeatureRarity();
        foreach (var item in items)
        {
            r._docs++;
            foreach (var v in item.Genres.Concat(item.People).Concat(item.Tags).Concat(item.Studios).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                r._docFreq[v] = r._docFreq.GetValueOrDefault(v) + 1;
            }
        }

        return r;
    }

    /// <summary>Gets ln(1 + N / df); unseen values count as maximally rare.</summary>
    public double Idf(string value)
    {
        if (_docs == 0)
        {
            return 1;
        }

        var df = Math.Max(1, _docFreq.GetValueOrDefault(value));
        return Math.Log(1 + (_docs / (double)df));
    }
}
