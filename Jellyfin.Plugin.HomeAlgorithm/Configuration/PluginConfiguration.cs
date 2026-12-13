using Jellyfin.Plugin.HomeAlgorithm.Engine.Core;
using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.HomeAlgorithm.Configuration;

/// <summary>
/// Admin-tunable settings. Every value has a sensible default.
/// </summary>
public class PluginConfiguration : BasePluginConfiguration
{
    // ---- Web client ----

    /// <summary>Gets or sets a value indicating whether the home page script is injected into the web client.</summary>
    public bool InjectClientScript { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether index.html in the web folder is also patched on disk.
    /// Only needed if a reverse proxy or setup bypasses the in-memory injection.
    /// </summary>
    public bool PatchIndexFileOnDisk { get; set; }

    // ---- Sections ----

    public bool ShowContinueWatching { get; set; } = true;

    public bool ShowTopPicks { get; set; } = true;

    public bool ShowBecauseYouWatched { get; set; } = true;

    public bool ShowNewReleases { get; set; } = true;

    public bool ShowFavorites { get; set; } = true;

    public bool ShowGenres { get; set; } = true;

    public bool ShowPeople { get; set; } = true;

    public bool ShowHiddenGems { get; set; } = true;

    public bool ShowSomethingDifferent { get; set; } = true;

    public bool ShowShortOnTime { get; set; } = true;

    public bool ShowWatchAgain { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether titles watched by at least two other users are listed.</summary>
    public bool ShowPopular { get; set; } = true;

    /// <summary>Gets or sets the number of "{Genre} for you" rows.</summary>
    public int GenreRows { get; set; } = 2;

    /// <summary>Gets or sets the number of "More from {person}" rows.</summary>
    public int PeopleRows { get; set; } = 2;

    /// <summary>Gets or sets the longest movie that counts as short, in minutes.</summary>
    public int ShortMovieMinutes { get; set; } = 100;

    /// <summary>Gets or sets how long a title must have been in the library to count as a hidden gem.</summary>
    public int HiddenGemMinAgeDays { get; set; } = 90;

    /// <summary>Gets or sets the number of items per row.</summary>
    public int ItemsPerRow { get; set; } = 20;

    /// <summary>Gets or sets the number of "Because you watched" rows.</summary>
    public int BecauseYouWatchedRows { get; set; } = 3;

    /// <summary>Gets or sets the minimum number of items a recommendation row needs to be shown.</summary>
    public int MinItemsPerRow { get; set; } = 6;

    /// <summary>Gets or sets how recently an item must have been added to count as a new release.</summary>
    public int NewReleaseAddedDays { get; set; } = 30;

    /// <summary>Gets or sets how recently an item must have premiered to count as a new release.</summary>
    public int NewReleasePremiereMonths { get; set; } = 12;

    // ---- Algorithm ----

    /// <summary>Gets or sets after how many days a watched title counts half as much toward your taste.</summary>
    public double RecencyHalfLifeDays { get; set; } = 90;

    public double WeightGenre { get; set; } = 0.35;

    public double WeightPeople { get; set; } = 0.25;

    public double WeightTags { get; set; } = 0.15;

    public double WeightStudio { get; set; } = 0.10;

    public double WeightDecade { get; set; } = 0.05;

    public double WeightRating { get; set; } = 0.10;

    /// <summary>Gets or sets how strongly a row is pushed to mix genres (0 = off, 1 = max).</summary>
    public double DiversityPenalty { get; set; } = 0.15;

    /// <summary>Gets or sets the share of item-to-item similarity in "Because you watched" (the rest is taste score).</summary>
    public double BecauseYouWatchedSimilarityShare { get; set; } = 0.7;

    /// <summary>Gets or sets the minimum similarity (0–1) a title needs to appear in a "Because you watched" row.</summary>
    public double MinSimilarity { get; set; } = 0.2;

    /// <summary>Gets or sets how long a computed home page is cached per user, in minutes.</summary>
    public int CacheMinutes { get; set; } = 15;

    public ScoringWeights ToWeights() => new()
    {
        Genre = WeightGenre,
        People = WeightPeople,
        Tag = WeightTags,
        Studio = WeightStudio,
        Decade = WeightDecade,
        Rating = WeightRating,
    };
}
