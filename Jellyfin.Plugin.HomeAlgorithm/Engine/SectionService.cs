using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.HomeAlgorithm.Configuration;
using Jellyfin.Plugin.HomeAlgorithm.Engine.Core;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.TV;
using MediaBrowser.Model.Querying;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.HomeAlgorithm.Engine;

/// <summary>
/// Builds the personalised home page for a user.
/// </summary>
public class SectionService
{
    private readonly ILibraryManager _libraryManager;
    private readonly IUserDataManager _userDataManager;
    private readonly ITVSeriesManager _tvSeriesManager;
    private readonly LibraryFeatureReader _features;
    private readonly ServerPopularity _popularity;
    private readonly ILogger<SectionService> _logger;
    private readonly ConcurrentDictionary<Guid, (DateTime BuiltUtc, HomeLayout Layout)> _cache = new();

    public SectionService(
        ILibraryManager libraryManager,
        IUserDataManager userDataManager,
        ITVSeriesManager tvSeriesManager,
        LibraryFeatureReader features,
        ServerPopularity popularity,
        ILogger<SectionService> logger)
    {
        _libraryManager = libraryManager;
        _userDataManager = userDataManager;
        _tvSeriesManager = tvSeriesManager;
        _features = features;
        _popularity = popularity;
        _logger = logger;
    }

    private static PluginConfiguration Config => Plugin.Instance?.Configuration ?? new PluginConfiguration();

    public void Invalidate(Guid userId) => _cache.TryRemove(userId, out _);

    public void InvalidateAll() => _cache.Clear();

    public HomeLayout GetHome(User user, bool forceRefresh = false)
    {
        var cfg = Config;
        if (!forceRefresh
            && _cache.TryGetValue(user.Id, out var hit)
            && DateTime.UtcNow - hit.BuiltUtc < TimeSpan.FromMinutes(Math.Max(0, cfg.CacheMinutes)))
        {
            return hit.Layout;
        }

        var started = DateTime.UtcNow;
        var layout = Build(user, cfg);
        _cache[user.Id] = (DateTime.UtcNow, layout);
        _logger.LogDebug("Built home for {User} in {Ms} ms", user.Username, (DateTime.UtcNow - started).TotalMilliseconds);
        return layout;
    }

    /// <summary>Gets the taste profile for a user (for debugging and "why this?" features).</summary>
    public TasteProfile GetProfile(User user)
    {
        var history = LoadHistory(user, Config);
        return history.Profile;
    }

    /// <summary>Builds the rows in page order; each method skips itself when switched off or too short.</summary>
    private HomeLayout Build(User user, PluginConfiguration cfg)
    {
        var history = LoadHistory(user, cfg);
        var ctx = new BuildContext(user, cfg, history, LoadCandidates(user, history), _features);

        AddContinue(ctx);
        AddFavorites(ctx);
        AddTopPicks(ctx);
        AddNextBecauseYouWatched(ctx);
        AddNewReleases(ctx);
        AddNextGenre(ctx);
        AddPopular(ctx);
        AddNextPerson(ctx);
        AddNextBecauseYouWatched(ctx);
        AddHiddenGems(ctx);
        AddNextGenre(ctx);
        AddShortOnTime(ctx);
        AddNextPerson(ctx);

        // Whatever is left: one of each by default, more if the admin raised the row counts.
        bool added;
        do
        {
            added = AddNextBecauseYouWatched(ctx);
            added |= AddNextGenre(ctx);
            added |= AddNextPerson(ctx);
        }
        while (added);

        AddSomethingDifferent(ctx);
        AddWatchAgain(ctx);
        return ctx.Layout;
    }

    private void AddContinue(BuildContext ctx)
    {
        if (ctx.Config.ShowContinueWatching)
        {
            ctx.Add(new SectionLayout("continue", SectionType.Continue, "Continue watching", BuildContinue(ctx.User, ctx.History, ctx.RowSize)));
        }
    }

    private static void AddFavorites(BuildContext ctx)
    {
        if (ctx.Config.ShowFavorites)
        {
            var ids = ctx.Scored
                .Where(s => ctx.Candidates[s.Features.Id].IsFavorite)
                .OrderByDescending(s => s.Score)
                .Take(ctx.RowSize)
                .Select(s => s.Features.Id)
                .ToList();
            ctx.Add(new SectionLayout("favorites", SectionType.Favorites, "Your favourites", ids));
        }
    }

    private static void AddTopPicks(BuildContext ctx)
    {
        if (ctx.Config.ShowTopPicks)
        {
            var title = ctx.History.Profile.IsEmpty ? "Highly rated in your library" : "Top picks for you";
            ctx.Add(new SectionLayout("top-picks", SectionType.TopPicks, title, ctx.Rank(ctx.Scored)));
        }
    }

    private static bool AddNextBecauseYouWatched(BuildContext ctx)
    {
        var cfg = ctx.Config;
        if (!cfg.ShowBecauseYouWatched || ctx.BecauseYouWatchedCount >= cfg.BecauseYouWatchedRows)
        {
            return false;
        }

        var weights = cfg.ToWeights();
        var share = Math.Clamp(cfg.BecauseYouWatchedSimilarityShare, 0, 1);
        var minSimilarity = Math.Clamp(cfg.MinSimilarity, 0, 1);
        while (ctx.Seeds.TryDequeue(out var seed))
        {
            var similar = ctx.Scored
                .Where(s => !ctx.UsedInBecauseYouWatched.Contains(s.Features.Id))
                .Select(s => (Item: s, Sim: Scorer.Similarity(seed.Features, s.Features, weights, ctx.Rarity)))
                .Where(x => x.Sim >= minSimilarity)
                .Select(x => ctx.Penalize(new ScoredItem(x.Item.Features, (share * x.Sim) + ((1 - share) * x.Item.Score))))
                .OrderByDescending(x => x.Score)
                .Take(ctx.RowSize)
                .Select(x => x.Features.Id)
                .ToList();
            if (similar.Count < ctx.MinItems)
            {
                continue;
            }

            ctx.UsedInBecauseYouWatched.UnionWith(similar);
            ctx.BecauseYouWatchedCount++;
            var seedName = ctx.History.Names.GetValueOrDefault(seed.Features.Id, "something");
            ctx.Add(new SectionLayout(
                "byw-" + seed.Features.Id.ToString("N"),
                SectionType.BecauseYouWatched,
                "Because you watched " + seedName,
                similar)
            {
                SeedItemId = seed.Features.Id,
            });
            return true;
        }

        return false;
    }

    private static void AddNewReleases(BuildContext ctx)
    {
        if (!ctx.Config.ShowNewReleases)
        {
            return;
        }

        var now = ctx.Now;
        var addedCutoff = now.AddDays(-Math.Max(0, ctx.Config.NewReleaseAddedDays));
        var premiereCutoff = now.AddMonths(-Math.Max(0, ctx.Config.NewReleasePremiereMonths));
        var fresh = ctx.Scored
            .Where(s =>
            {
                var item = ctx.Candidates[s.Features.Id].Item;
                return item.DateCreated >= addedCutoff || (item.PremiereDate is DateTime p && p >= premiereCutoff && p <= now);
            })
            .Select(s =>
            {
                // Newer is better: blend taste with freshness (1 = today, 0 = at the cutoff).
                var item = ctx.Candidates[s.Features.Id].Item;
                var date = item.PremiereDate is DateTime p && p >= premiereCutoff ? p : item.DateCreated;
                var span = Math.Max(1, (now - premiereCutoff).TotalDays);
                var freshness = Math.Clamp(1 - ((now - date).TotalDays / span), 0, 1);
                return new ScoredItem(s.Features, (0.7 * s.Score) + (0.3 * freshness));
            });
        ctx.Add(new SectionLayout("new-releases", SectionType.NewReleases, "New releases for you", ctx.Rank(fresh)));
    }

    private static bool AddNextGenre(BuildContext ctx)
    {
        if (!ctx.Config.ShowGenres || !ctx.Genres.TryDequeue(out var genre))
        {
            return false;
        }

        var ids = ctx.Rank(ctx.Scored.Where(s => s.Features.Genres.Contains(genre, StringComparer.OrdinalIgnoreCase)));
        ctx.Add(new SectionLayout("genre-" + genre, SectionType.Genre, genre + " for you", ids));
        return true;
    }

    private static bool AddNextPerson(BuildContext ctx)
    {
        if (!ctx.Config.ShowPeople || !ctx.People.TryDequeue(out var person))
        {
            return false;
        }

        var ids = ctx.Rank(ctx.Scored.Where(s => RowRules.HasPerson(s.Features, person)));
        ctx.Add(new SectionLayout("person-" + person, SectionType.Person, "More from " + person, ids));
        return true;
    }

    private void AddPopular(BuildContext ctx)
    {
        if (ctx.Config.ShowPopular)
        {
            // Limiting to candidates keeps out watched titles and anything this user may not access.
            var ids = RowRules.RankPopular(_popularity.GetViewers(), ctx.User.Id)
                .Where(ctx.Candidates.ContainsKey)
                .Take(ctx.RowSize)
                .ToList();
            ctx.Add(new SectionLayout("popular", SectionType.Popular, "Popular on this server", ids));
        }
    }

    private static void AddHiddenGems(BuildContext ctx)
    {
        if (ctx.Config.ShowHiddenGems && !ctx.History.Profile.IsEmpty)
        {
            var gems = ctx.Scored
                .Where(s => RowRules.IsHiddenGem(s.Features, ctx.Candidates[s.Features.Id].Item.DateCreated, ctx.Now, ctx.Config.HiddenGemMinAgeDays))
                .Select(s => new ScoredItem(s.Features, (0.5 * s.Score) + (0.5 * Scorer.RatingScore(s.Features.CommunityRating))));
            ctx.Add(new SectionLayout("hidden-gems", SectionType.HiddenGems, "Hidden gems", ctx.Rank(gems)), ctx.MinItems);
        }
    }

    private static void AddShortOnTime(BuildContext ctx)
    {
        if (ctx.Config.ShowShortOnTime)
        {
            var quick = ctx.Scored.Where(s =>
                ctx.Candidates[s.Features.Id].Item is Movie movie && RowRules.IsShort(movie.RunTimeTicks, ctx.Config.ShortMovieMinutes));
            ctx.Add(new SectionLayout("short-on-time", SectionType.ShortOnTime, "Short on time", ctx.Rank(quick)), ctx.MinItems);
        }
    }

    private static void AddSomethingDifferent(BuildContext ctx)
    {
        if (ctx.Config.ShowSomethingDifferent && !ctx.History.Profile.IsEmpty)
        {
            var different = ctx.Scored
                .Where(s => RowRules.IsSomethingDifferent(s.Features, ctx.History.Profile))
                .Select(s => new ScoredItem(s.Features, Scorer.RatingScore(s.Features.CommunityRating)));
            ctx.Add(new SectionLayout("something-different", SectionType.SomethingDifferent, "Something different", ctx.Rank(different)), ctx.MinItems);
        }
    }

    private void AddWatchAgain(BuildContext ctx)
    {
        if (ctx.Config.ShowWatchAgain)
        {
            var ids = ctx.History.Finished
                .Where(f => RowRules.IsWatchAgain(f.LastPlayedUtc, f.Favorite, f.Rewatched, ctx.Now))
                .OrderByDescending(f => f.Favorite)
                .ThenByDescending(f => f.Rewatched)
                .ThenBy(f => f.LastPlayedUtc)
                .Where(f => f.Item is not Series || IsFullyWatched(ctx.User, f.Item.Id))
                .Take(ctx.RowSize)
                .Select(f => f.Item.Id)
                .ToList();
            ctx.Add(new SectionLayout("watch-again", SectionType.WatchAgain, "Watch again", ids));
        }
    }

    private bool IsFullyWatched(User user, Guid seriesId)
        => _libraryManager.GetItemList(new InternalItemsQuery(user)
        {
            AncestorIds = new[] { seriesId },
            IncludeItemTypes = new[] { BaseItemKind.Episode },
            Recursive = true,
            IsPlayed = false,
            IsVirtualItem = false,
            Limit = 1,
        }).Count == 0;

    private List<Guid> BuildContinue(User user, History history, int rowSize)
    {
        // Resumable movies/episodes, newest activity first.
        var entries = history.Resumable
            .Select(x => (x.Item.Id, Activity: x.LastPlayedUtc, SeriesId: (x.Item as Episode)?.SeriesId))
            .ToList();

        // Next episode of every series in progress.
        var resumingSeries = new HashSet<Guid>(entries.Where(e => e.SeriesId.HasValue).Select(e => e.SeriesId!.Value));
        try
        {
            var nextUp = _tvSeriesManager.GetNextUp(
                new NextUpQuery
                {
                    User = user,
                    Limit = rowSize,
                    EnableResumable = false,
                },
                new DtoOptions(false));

            foreach (var ep in nextUp.Items.OfType<Episode>())
            {
                if (resumingSeries.Contains(ep.SeriesId))
                {
                    continue;
                }

                var activity = history.SeriesLastPlayed.GetValueOrDefault(ep.SeriesId, DateTime.MinValue);
                entries.Add((ep.Id, activity, ep.SeriesId));
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Next up lookup failed; continuing without it");
        }

        return entries
            .OrderByDescending(e => e.Activity)
            .Select(e => e.Id)
            .Distinct()
            .Take(rowSize)
            .ToList();
    }

    private History LoadHistory(User user, PluginConfiguration cfg)
    {
        var history = new History();

        var played = _libraryManager.GetItemList(new InternalItemsQuery(user)
        {
            IncludeItemTypes = new[] { BaseItemKind.Movie, BaseItemKind.Episode },
            Recursive = true,
            IsPlayed = true,
            IsVirtualItem = false,
        });
        var resumable = _libraryManager.GetItemList(new InternalItemsQuery(user)
        {
            IncludeItemTypes = new[] { BaseItemKind.Movie, BaseItemKind.Episode },
            Recursive = true,
            IsResumable = true,
            IsVirtualItem = false,
        });

        var all = played.Concat(resumable).DistinctBy(i => i.Id).ToList();
        var userData = _userDataManager.GetUserDataBatch(all, user);

        // Movies count on their own; episodes are rolled up onto their series.
        var movieEntries = new List<(BaseItem Item, double Completion, DateTime Last, bool Fav, int Plays)>();
        var seriesAgg = new Dictionary<Guid, (int Episodes, DateTime Last, bool Fav, int Plays)>();

        foreach (var item in all)
        {
            if (!userData.TryGetValue(item.Id, out var data) || data is null)
            {
                continue;
            }

            var last = data.LastPlayedDate ?? item.DateCreated;
            var completion = data.Played
                ? 1.0
                : item.RunTimeTicks is long rt && rt > 0 ? Math.Clamp(data.PlaybackPositionTicks / (double)rt, 0, 1) : 0.5;

            // Also true for something already watched that is now being rewatched.
            if (data.PlaybackPositionTicks > 0)
            {
                history.Resumable.Add((item, last));
            }

            if (item is Episode ep)
            {
                var sid = ep.SeriesId;
                if (sid == Guid.Empty)
                {
                    continue;
                }

                seriesAgg.TryGetValue(sid, out var agg);
                seriesAgg[sid] = (
                    agg.Episodes + (data.Played ? 1 : 0),
                    last > agg.Last ? last : agg.Last,
                    agg.Fav || data.IsFavorite,
                    agg.Plays + Math.Max(0, data.PlayCount - 1));
            }
            else
            {
                movieEntries.Add((item, completion, last, data.IsFavorite, Math.Max(1, data.PlayCount)));
            }
        }

        history.Resumable.Sort((a, b) => b.LastPlayedUtc.CompareTo(a.LastPlayedUtc));

        // Resolve series items.
        var seriesItems = seriesAgg.Keys
            .Select(id => _libraryManager.GetItemById(id))
            .OfType<Series>()
            .ToList();
        var seriesFav = seriesItems.Count > 0 ? _userDataManager.GetUserDataBatch(seriesItems, user) : null;

        var featureSource = movieEntries.Select(m => m.Item).Concat(seriesItems).ToList();
        var features = _features.GetFeatures(featureSource);

        foreach (var m in movieEntries)
        {
            history.Watched.Add(new WatchedItem(features[m.Item.Id])
            {
                Completion = m.Completion,
                LastPlayedUtc = m.Last,
                IsFavorite = m.Fav,
                PlayCount = m.Plays,
            });
            history.Names[m.Item.Id] = m.Item.Name;
            history.SeenIds.Add(m.Item.Id);
            if (m.Completion >= 1)
            {
                history.Finished.Add((m.Item, m.Last, m.Fav, m.Plays > 1));
            }
        }

        foreach (var s in seriesItems)
        {
            var agg = seriesAgg[s.Id];
            var fav = agg.Fav || (seriesFav is not null && seriesFav.TryGetValue(s.Id, out var sd) && sd?.IsFavorite == true);

            // A series becomes a strong signal after a few episodes; one pilot is a weak one.
            history.Watched.Add(new WatchedItem(features[s.Id])
            {
                Completion = Math.Min(1.0, 0.3 + (0.15 * agg.Episodes)),
                LastPlayedUtc = agg.Last,
                IsFavorite = fav,
                PlayCount = 1 + Math.Min(agg.Plays, 4),
            });
            history.Names[s.Id] = s.Name;
            history.SeenIds.Add(s.Id);
            history.SeriesLastPlayed[s.Id] = agg.Last;

            // Whether every episode was watched is only checked for series that would make the row.
            history.Finished.Add((s, agg.Last, fav, agg.Episodes > 0 && agg.Plays >= agg.Episodes));
        }

        history.Profile = TasteProfileCalculator.Build(history.Watched, DateTime.UtcNow, cfg.RecencyHalfLifeDays);
        return history;
    }

    /// <summary>Loads unwatched movies and series that were not started, with their favourite flag.</summary>
    private Dictionary<Guid, (BaseItem Item, bool IsFavorite)> LoadCandidates(User user, History history)
    {
        var items = _libraryManager.GetItemList(new InternalItemsQuery(user)
        {
            IncludeItemTypes = new[] { BaseItemKind.Movie, BaseItemKind.Series },
            Recursive = true,
            IsVirtualItem = false,
        });

        var userData = _userDataManager.GetUserDataBatch(items, user);
        return items
            .Where(i => !history.SeenIds.Contains(i.Id))
            .Where(i => !userData.TryGetValue(i.Id, out var d) || d is null || (!d.Played && d.PlaybackPositionTicks == 0))
            .DistinctBy(i => i.Id)
            .ToDictionary(i => i.Id, i => (i, userData.TryGetValue(i.Id, out var d) && d?.IsFavorite == true));
    }

    private sealed class History
    {
        public List<WatchedItem> Watched { get; } = new();

        public List<(BaseItem Item, DateTime LastPlayedUtc)> Resumable { get; } = new();

        /// <summary>Gets finished movies, and series with any watched episode.</summary>
        public List<(BaseItem Item, DateTime LastPlayedUtc, bool Favorite, bool Rewatched)> Finished { get; } = new();

        public Dictionary<Guid, string> Names { get; } = new();

        public HashSet<Guid> SeenIds { get; } = new();

        public Dictionary<Guid, DateTime> SeriesLastPlayed { get; } = new();

        public TasteProfile Profile { get; set; } = new();
    }

    /// <summary>Everything the row builders share while one home page is being built.</summary>
    private sealed class BuildContext
    {
        private readonly Dictionary<Guid, int> _timesShown = new();

        public BuildContext(
            User user,
            PluginConfiguration config,
            History history,
            Dictionary<Guid, (BaseItem Item, bool IsFavorite)> candidates,
            LibraryFeatureReader reader)
        {
            User = user;
            Config = config;
            History = history;
            Candidates = candidates;
            RowSize = Math.Clamp(config.ItemsPerRow, 1, 100);
            MinItems = Math.Max(1, config.MinItemsPerRow);
            Layout = new HomeLayout { ProfileItemCount = history.Profile.ItemCount };

            var weights = config.ToWeights();
            var features = reader.GetFeatures(candidates.Values.Select(c => c.Item).ToList());
            Scored = features.Values.Select(f => new ScoredItem(f, Scorer.Score(history.Profile, f, weights))).ToList();

            var watched = history.Watched.Select(w => w.Features).ToList();
            Rarity = FeatureRarity.From(features.Values.Concat(watched));
            Seeds = new Queue<WatchedItem>(history.Watched
                .Where(w => w.Completion >= 0.9)
                .OrderByDescending(w => w.LastPlayedUtc)
                .Take(Math.Max(1, config.BecauseYouWatchedRows) * 3));
            Genres = new Queue<string>(RowRules.PickGenres(history.Profile, features.Values.ToList(), Rarity, config.GenreRows, MinItems));
            People = new Queue<string>(RowRules.PickPeople(history.Profile, watched, features.Values.ToList(), config.PeopleRows));
        }

        public DateTime Now { get; } = DateTime.UtcNow;

        public User User { get; }

        public PluginConfiguration Config { get; }

        public History History { get; }

        public Dictionary<Guid, (BaseItem Item, bool IsFavorite)> Candidates { get; }

        public List<ScoredItem> Scored { get; }

        public FeatureRarity Rarity { get; }

        public int RowSize { get; }

        public int MinItems { get; }

        public HomeLayout Layout { get; }

        public Queue<WatchedItem> Seeds { get; }

        public HashSet<Guid> UsedInBecauseYouWatched { get; } = new();

        public int BecauseYouWatchedCount { get; set; }

        public Queue<string> Genres { get; }

        public Queue<string> People { get; }

        public ScoredItem Penalize(ScoredItem item)
            => item with { Score = RowRules.WithRepeatPenalty(item.Score, _timesShown.GetValueOrDefault(item.Features.Id)) };

        /// <summary>Ranks items for a row: fewer repeats from earlier rows, and a mix of genres.</summary>
        public List<Guid> Rank(IEnumerable<ScoredItem> items)
            => Scorer.RankDiverse(items.Select(Penalize), RowSize, Config.DiversityPenalty).Select(s => s.Features.Id).ToList();

        /// <summary>Adds a row to the page, unless it has fewer than <paramref name="minItems"/> items.</summary>
        public void Add(SectionLayout section, int minItems = 1)
        {
            if (section.ItemIds.Count < minItems)
            {
                return;
            }

            Layout.Sections.Add(section);
            foreach (var id in section.ItemIds)
            {
                _timesShown[id] = _timesShown.GetValueOrDefault(id) + 1;
            }
        }
    }
}
