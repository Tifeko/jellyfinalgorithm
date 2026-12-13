# Home Algorithm for Jellyfin

> [!WARNING]
> **This project is vibe coded.** The code was written by an AI (Claude) and has not been thoroughly reviewed
> by a human. It has automated tests and was tried on a small test server, but not on a large real library.
> Expect bugs, back up your Jellyfin config before installing, and use it at your own risk.

A Jellyfin **12.4** server plugin that replaces the web home page with rows based on what each user has watched:

| Row | What's in it |
| --- | --- |
| Continue watching | Half-watched titles and the next episode of shows in progress |
| Your favourites | Titles you marked with a heart but haven't watched |
| Top picks for you | Unwatched titles ranked against your whole watch history |
| Because you watched X (up to 3) | Titles similar to something you finished recently |
| New releases for you | Recently added or premiered titles, ranked by taste |
| {Genre} for you (up to 2) | Your most distinctive genres |
| Popular on this server | Titles at least two *other* users watched. Never shows who |
| More from {person} (up to 2) | Directors and actors from two or more titles you've watched |
| Hidden gems | Rated 7+ and in the library for 90+ days, still unwatched |
| Short on time | Movies of 100 minutes or less |
| Something different | Rated 7+, outside your top three genres |
| Watch again | Finished favourites, rewatches and titles last played 180+ days ago |

Rows without enough titles are left out, so small libraries get a shorter page. A title's score is halved each
time it has already been shown, which keeps rows from repeating each other. Every row can be switched off.
"Popular on this server" can be up to an hour behind.

It has no dependency on other plugins and does not modify Jellyfin's files. "Show classic home" at the
bottom of the page switches back to the normal home page (remembered per browser).

## Try it

Needs Docker or Podman, plus `curl` and `jq`. The .NET SDK runs in a container.

```bash
scripts/build.sh             # run tests, build the plugin
scripts/make-test-media.sh   # fake library: 10-second clips named after real titles
scripts/server.sh up         # start Jellyfin 12.4 with the plugin
scripts/seed-test-server.sh  # setup wizard, libraries, some watch history
```

Open <http://127.0.0.1:8096> and sign in as `test` / `test`. Use `127.0.0.1` rather than `localhost`:
rootless Podman can reset IPv6 connections. The weak login is for this throwaway server only.

After a code change: `scripts/build.sh && scripts/server.sh restart`.
To start over: `scripts/server.sh down`, then delete `docker/config` and `docker/cache`.

## Install on a real server

Copy `docker/plugins/HomeAlgorithm/` to `<jellyfin config>/plugins/HomeAlgorithm_1.0.0.0/` and restart Jellyfin.
Settings are under Dashboard → Plugins → Home Algorithm.

## How ranking works

Each watched title adds weight to its genres, cast and crew, tags, studios and decade. The weight depends on
how much was watched, how recently (halves every 90 days), rewatches, and whether it is a favourite.
Unwatched titles are scored against that profile, and a diversity penalty stops one genre filling a row.
"Because you watched" compares titles directly and counts rare shared traits more than common ones like "Drama".

The scoring code is in `Jellyfin.Plugin.HomeAlgorithm/Engine/Core` and has no Jellyfin dependencies.

## API for other clients

Native apps draw their own home page, so they need to call this API to show the rows.
Use a normal Jellyfin token: `Authorization: MediaBrowser Token="..."`.

| Endpoint | Returns |
| --- | --- |
| `GET /HomeAlgorithm/Home` | `{ ProfileItemCount, Sections: [{ Id, Type, Title, SeedItemId, Items }] }` |
| `GET /HomeAlgorithm/Profile?top=15` | The user's strongest genres, people, studios, tags and decades |

`Items` are standard Jellyfin item objects. `Type` is one of `Continue`, `Favorites`, `TopPicks`,
`BecauseYouWatched`, `NewReleases`, `Genre`, `Popular`, `Person`, `HiddenGems`, `ShortOnTime`,
`SomethingDifferent` or `WatchAgain`. Show unknown types as a normal row, since more may be added.
Both accept `userId`; only admins can request another user. `Home?refresh=true` skips the cache.
