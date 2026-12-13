using Jellyfin.Plugin.HomeAlgorithm.Engine.Core;
using Xunit;

namespace Jellyfin.Plugin.HomeAlgorithm.Tests;

public class EngineTests
{
    private static readonly DateTime Now = new(2026, 12, 13, 12, 0, 0, DateTimeKind.Utc);
    private static readonly ScoringWeights W = new();

    private static ItemFeatures Item(string[] genres, string[]? people = null, int? decade = null, float? rating = null, string[]? tags = null)
        => new(Guid.NewGuid())
        {
            Genres = genres,
            People = people ?? Array.Empty<string>(),
            Tags = tags ?? Array.Empty<string>(),
            Decade = decade,
            CommunityRating = rating,
        };

    private static WatchedItem Watched(ItemFeatures f, double daysAgo = 0, bool fav = false, double completion = 1, int plays = 1)
        => new(f) { LastPlayedUtc = Now.AddDays(-daysAgo), IsFavorite = fav, Completion = completion, PlayCount = plays };

    [Fact]
    public void ItemWeight_HalvesAfterOneHalfLife()
    {
        var f = Item(new[] { "Drama" });
        var fresh = TasteProfileCalculator.ItemWeight(Watched(f, 0), Now, 90);
        var old = TasteProfileCalculator.ItemWeight(Watched(f, 90), Now, 90);
        Assert.Equal(1.0, fresh, 6);
        Assert.Equal(0.5, old, 6);
    }

    [Fact]
    public void ItemWeight_FavouriteDoubles_PartialCompletionScales_RewatchBonus()
    {
        var f = Item(new[] { "Drama" });
        Assert.Equal(2.0, TasteProfileCalculator.ItemWeight(Watched(f, fav: true), Now, 90), 6);
        Assert.Equal(0.4, TasteProfileCalculator.ItemWeight(Watched(f, completion: 0.4), Now, 90), 6);
        Assert.Equal(1.5, TasteProfileCalculator.ItemWeight(Watched(f, plays: 3), Now, 90), 6);
        Assert.Equal(2.0, TasteProfileCalculator.ItemWeight(Watched(f, plays: 50), Now, 90), 6); // capped
    }

    [Fact]
    public void Build_NormalisesEachDimension()
    {
        var p = TasteProfileCalculator.Build(
            new[]
            {
                Watched(Item(new[] { "Sci-Fi", "Action" }, new[] { "actor:A" }, 1990)),
                Watched(Item(new[] { "Sci-Fi" }, new[] { "actor:B" }, 2010)),
            },
            Now,
            90);

        Assert.Equal(2, p.ItemCount);
        Assert.Equal(1.0, p.Genres.Values.Sum(), 6);
        Assert.Equal(1.0, p.People.Values.Sum(), 6);
        Assert.Equal(1.0, p.Decades.Values.Sum(), 6);
        Assert.True(p.Genres["Sci-Fi"] > p.Genres["Action"]);
        Assert.Equal(2.0 / 3.0, p.Genres["sci-fi"], 6); // case-insensitive
    }

    [Fact]
    public void Build_EmptyHistory_GivesEmptyProfile()
    {
        var p = TasteProfileCalculator.Build(Array.Empty<WatchedItem>(), Now, 90);
        Assert.True(p.IsEmpty);
        Assert.Equal(Scorer.RatingScore(8) * W.Rating / W.Total, Scorer.Score(p, Item(new[] { "Drama" }, rating: 8), W), 6);
    }

    [Fact]
    public void Score_PrefersItemsMatchingTheProfile()
    {
        var p = TasteProfileCalculator.Build(
            new[]
            {
                Watched(Item(new[] { "Sci-Fi" }, new[] { "director:Villeneuve" }, 2010)),
                Watched(Item(new[] { "Sci-Fi", "Thriller" }, new[] { "director:Villeneuve" }, 2010)),
                Watched(Item(new[] { "Comedy" }, null, 1990), daysAgo: 400),
            },
            Now,
            90);

        var scifi = Scorer.Score(p, Item(new[] { "Sci-Fi" }, new[] { "director:Villeneuve" }, 2010, 7), W);
        var comedy = Scorer.Score(p, Item(new[] { "Comedy" }, null, 1990, 7), W);
        var romance = Scorer.Score(p, Item(new[] { "Romance" }, null, 1950, 7), W);

        Assert.True(scifi > comedy, $"{scifi} > {comedy}");
        Assert.True(comedy > romance, $"{comedy} > {romance}");
        Assert.InRange(scifi, 0, 1);
    }

    [Fact]
    public void DimensionMatch_IsFractionOfBestAchievable()
    {
        var dim = new Dictionary<string, double> { ["A"] = 0.6, ["B"] = 0.3, ["C"] = 0.1 };
        Assert.Equal(1.0, Scorer.DimensionMatch(dim, new[] { "A" }), 6);
        Assert.Equal(0.5, Scorer.DimensionMatch(dim, new[] { "B" }), 6);
        Assert.Equal(1.0, Scorer.DimensionMatch(dim, new[] { "A", "B" }), 6);
        Assert.Equal(0.0, Scorer.DimensionMatch(dim, new[] { "Z" }), 6);
        Assert.Equal(0.0, Scorer.DimensionMatch(dim, Array.Empty<string>()), 6);
    }

    [Fact]
    public void Similarity_IdenticalIsOne_DisjointIsZero()
    {
        var a = Item(new[] { "Sci-Fi", "Action" }, new[] { "actor:X" }, 1990, tags: new[] { "robots" });
        var same = new ItemFeatures(Guid.NewGuid()) { Genres = a.Genres, People = a.People, Tags = a.Tags, Studios = a.Studios, Decade = a.Decade };
        var other = Item(new[] { "Romance" }, new[] { "actor:Y" }, 1950);

        // Studios are empty on both, so the maximum is the sum of the other dimensions.
        var max = (W.Genre + W.People + W.Tag + W.Decade) / (W.Genre + W.People + W.Tag + W.Studio + W.Decade);
        Assert.Equal(max, Scorer.Similarity(a, same, W), 6);
        Assert.Equal(0, Scorer.Similarity(a, other, W), 6);
        Assert.Equal(1 / Math.Sqrt(2), Scorer.Cosine(new[] { "A", "B" }, new[] { "A" }), 6);
    }

    [Fact]
    public void Similarity_WithRarity_RareSharedValueBeatsCommonOne()
    {
        var seed = Item(new[] { "Drama", "Cyberpunk" });
        var sharesCommon = Item(new[] { "Drama", "Romance" });
        var sharesRare = Item(new[] { "Cyberpunk", "Action" });

        // Drama is everywhere; Cyberpunk is rare.
        var corpus = new List<ItemFeatures> { seed, sharesCommon, sharesRare };
        for (var i = 0; i < 20; i++)
        {
            corpus.Add(Item(new[] { "Drama", "Comedy" }));
        }

        var rarity = FeatureRarity.From(corpus);
        Assert.True(rarity.Idf("Cyberpunk") > rarity.Idf("Drama"));

        // Without rarity both overlaps look the same.
        Assert.Equal(Scorer.Similarity(seed, sharesCommon, W), Scorer.Similarity(seed, sharesRare, W), 6);
        Assert.True(Scorer.Similarity(seed, sharesRare, W, rarity) > Scorer.Similarity(seed, sharesCommon, W, rarity));
    }

    [Fact]
    public void RankDiverse_SpreadsGenres()
    {
        var items = new List<ScoredItem>();
        for (var i = 0; i < 10; i++)
        {
            items.Add(new ScoredItem(Item(new[] { "Sci-Fi" }), 0.9 - (i * 0.001)));
        }

        items.Add(new ScoredItem(Item(new[] { "Comedy" }), 0.6));

        var noPenalty = Scorer.RankDiverse(items, 5, 0);
        Assert.All(noPenalty, x => Assert.Equal("Sci-Fi", x.Features.PrimaryGenre));

        var withPenalty = Scorer.RankDiverse(items, 5, 0.3);
        Assert.Contains(withPenalty, x => x.Features.PrimaryGenre == "Comedy");
        Assert.Equal("Sci-Fi", withPenalty[0].Features.PrimaryGenre); // the best still leads
    }

    [Fact]
    public void RankDiverse_HandlesSmallPools()
    {
        var items = new[] { new ScoredItem(Item(new[] { "A" }), 0.5) };
        Assert.Single(Scorer.RankDiverse(items, 10, 0.2));
        Assert.Empty(Scorer.RankDiverse(Array.Empty<ScoredItem>(), 10, 0.2));
        Assert.Empty(Scorer.RankDiverse(items, 0, 0.2));
    }
}
