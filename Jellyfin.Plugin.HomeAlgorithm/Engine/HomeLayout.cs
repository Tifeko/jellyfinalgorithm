using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.HomeAlgorithm.Engine;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SectionType
{
    Continue,
    TopPicks,
    BecauseYouWatched,
    NewReleases,
    Genre,
    Person,
    HiddenGems,
    SomethingDifferent,
    ShortOnTime,
    Favorites,
    WatchAgain,
    Popular,
}

/// <summary>A home page made of item id lists; turned into DTOs per request so user data stays fresh.</summary>
public sealed class HomeLayout
{
    public List<SectionLayout> Sections { get; } = new();

    public int ProfileItemCount { get; init; }
}

public sealed class SectionLayout
{
    public SectionLayout(string id, SectionType type, string title, IReadOnlyList<Guid> itemIds)
    {
        Id = id;
        Type = type;
        Title = title;
        ItemIds = itemIds;
    }

    public string Id { get; }

    public SectionType Type { get; }

    public string Title { get; }

    public Guid? SeedItemId { get; init; }

    public IReadOnlyList<Guid> ItemIds { get; }
}
