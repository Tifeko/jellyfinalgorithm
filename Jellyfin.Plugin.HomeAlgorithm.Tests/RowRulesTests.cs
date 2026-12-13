using Jellyfin.Plugin.HomeAlgorithm.Engine.Core;
using Xunit;

namespace Jellyfin.Plugin.HomeAlgorithm.Tests;

public class RowRulesTests
{
    private static readonly DateTime Now = new(2026, 12, 13, 12, 0, 0, DateTimeKind.Utc);

    private static ItemFeatures Item(string[] genres, string[]? people = null, float? rating = null)
        => new(Guid.NewGuid()) { Genres = genres, People = people ?? Array.Empty<string>(), CommunityRating = rating };

    private static TasteProfile Profile(params ItemFeatures[] watched)
        => TasteProfileCalculator.Build(watched.Select(f => new WatchedItem(f) { LastPlayedUtc = Now }), Now, 90);

    [Fact]
    public void PickGenres_PrefersDistinctiveGenre_AndNeedsEnoughItems()
    {
        var watched = new[] { Item(new[] { "Drama", "Sci-Fi" }), Item(new[] { "Drama", "Sci-Fi", "Western" }) };
        var candidates = Enumerable.Range(0, 20).Select(_ => Item(new[] { "Drama" }))
            .Concat(Enumerable.Range(0, 4).Select(_ => Item(new[] { "Sci-Fi" })))
            .Append(Item(new[] { "Western" }))
            .ToList();
        var rarity = FeatureRarity.From(candidates);

        Assert.Equal(new[] { "Sci-Fi", "Drama" }, RowRules.PickGenres(Profile(watched), candidates, rarity, 5, 4));
        Assert.Single(RowRules.PickGenres(Profile(watched), candidates, rarity, 1, 4));
        Assert.Empty(RowRules.PickGenres(Profile(watched), candidates, rarity, 0, 4));
    }

    [Fact]
    public void PickPeople_NeedsTwoWatchedAndThreeUnwatched_IgnoresWriters()
    {
        var g = new[] { "Drama" };
        var watched = new[]
        {
            Item(g, new[] { "director:Dee", "actor:Once", "writer:Penn", "actor:Few" }),
            Item(g, new[] { "director:Dee", "writer:Penn", "actor:Few" }),
        };
        var candidates = Enumerable.Range(0, 3).Select(_ => Item(g, new[] { "actor:Dee", "actor:Once", "writer:Penn" }))
            .Append(Item(g, new[] { "actor:Few" }))
            .ToList();

        Assert.Equal(new[] { "Dee" }, RowRules.PickPeople(Profile(watched), watched, candidates, 5));
        Assert.True(RowRules.HasPerson(candidates[0], "dee"));
        Assert.False(RowRules.HasPerson(candidates[0], "Penn"));
    }

    [Fact]
    public void PickPeople_DirectingAndActingInOneTitle_IsOneTitle()
    {
        var g = new[] { "Drama" };
        var watched = new[] { Item(g, new[] { "director:Dee", "actor:Dee" }) };
        var candidates = Enumerable.Range(0, 3).Select(_ => Item(g, new[] { "actor:Dee" })).ToList();
        Assert.Empty(RowRules.PickPeople(Profile(watched), watched, candidates, 5));
    }

    [Theory]
    [InlineData(0, 0.8)]
    [InlineData(1, 0.4)]
    [InlineData(2, 0.2)]
    public void RepeatPenalty_HalvesPerAppearance(int shown, double expected)
        => Assert.Equal(expected, RowRules.WithRepeatPenalty(0.8, shown), 6);

    [Theory]
    [InlineData(7.0f, 90, true)]
    [InlineData(7.0f, 89, false)]
    [InlineData(6.9f, 200, false)]
    [InlineData(null, 200, false)]
    public void HiddenGem_NeedsRatingAndAge(float? rating, int ageDays, bool expected)
        => Assert.Equal(expected, RowRules.IsHiddenGem(Item(new[] { "Drama" }, rating: rating), Now.AddDays(-ageDays), Now, 90));

    [Fact]
    public void SomethingDifferent_AvoidsTopThreeGenres()
    {
        var p = Profile(
            Item(new[] { "A", "B", "C", "D" }),
            Item(new[] { "A", "B", "C" }));

        Assert.True(RowRules.IsSomethingDifferent(Item(new[] { "D" }, rating: 8), p));
        Assert.True(RowRules.IsSomethingDifferent(Item(new[] { "Z" }, rating: 8), p));
        Assert.False(RowRules.IsSomethingDifferent(Item(new[] { "Z", "c" }, rating: 8), p));
        Assert.False(RowRules.IsSomethingDifferent(Item(new[] { "Z" }, rating: 6), p));
        Assert.False(RowRules.IsSomethingDifferent(Item(new[] { "Z" }), p));
        Assert.False(RowRules.IsSomethingDifferent(Item(Array.Empty<string>(), rating: 8), p));
    }

    [Fact]
    public void Short_IsInclusive_AndNeedsARuntime()
    {
        Assert.True(RowRules.IsShort(TimeSpan.FromMinutes(100).Ticks, 100));
        Assert.False(RowRules.IsShort(TimeSpan.FromMinutes(101).Ticks, 100));
        Assert.False(RowRules.IsShort(null, 100));
        Assert.False(RowRules.IsShort(0, 100));
    }

    [Theory]
    [InlineData(10, true, true, false)] // too recent, even for a favourite
    [InlineData(40, true, false, true)]
    [InlineData(40, false, true, true)]
    [InlineData(40, false, false, false)]
    [InlineData(200, false, false, true)]
    public void WatchAgain_Rules(int daysAgo, bool favorite, bool rewatched, bool expected)
        => Assert.Equal(expected, RowRules.IsWatchAgain(Now.AddDays(-daysAgo), favorite, rewatched, Now));

    [Fact]
    public void RankPopular_NeedsTwoOtherViewers()
    {
        var self = Guid.NewGuid();
        var (a, b, c) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var (three, two, selfPlusOne, one) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var viewers = new Dictionary<Guid, IReadOnlySet<Guid>>
        {
            [one] = new HashSet<Guid> { a },
            [two] = new HashSet<Guid> { a, b },
            [selfPlusOne] = new HashSet<Guid> { self, a },
            [three] = new HashSet<Guid> { a, b, c },
        };

        Assert.Equal(new[] { three, two }, RowRules.RankPopular(viewers, self));
    }
}
