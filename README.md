# TaggerFin

A [Jellyfin](https://jellyfin.org/) plugin that tidies the album artists and genres in your music library, using
[MusicBrainz](https://musicbrainz.org/).

If one band shows up as *Hed PE*, *(hed) Planet Earth* and *(həd) p.e.*, each with a few albums, TaggerFin makes them
one artist. It also suggests good genres for each artist, and lets you decide what gets used.

It starts in preview mode: you see every change before anything happens, and you can undo it afterward.

![Unify › Genres, with two MusicBrainz genres suggested for each artist](docs/genres.png)

*Screenshots use a small made-up library.*

## Features

**Album artists**

- One name per artist, taken from MusicBrainz, however each album spells it.
- Your own rules win. Prefer *Tarja Turunen* to MusicBrainz's *Tarja*? Add a rule.
- The overview lists the albums that still need work.
- Look-alike names, such as *Static-X* typed with two different hyphens, are listed so you can merge them.
- If a name could mean two artists, TaggerFin leaves it alone and tells you.
- Songs keep their own artist credits, "feat." and all.

**Genres**

- Suggests the two genres MusicBrainz's community votes for most. Press **Use these**, or choose your own.
- Suggests more from similar artists in your library, and from genres you already have as you type.
- Genre mapping cleans up names everywhere: turn `hip hop` into `Hip-Hop`, or add *Metal* to anything with *death* in it.

![Choosing genres for one artist](docs/chooser.png)

**Write tags (off by default)**

- Copies what Jellyfin has into your music files, so other players see it too.
- Search for an album's metadata and its songs' lyrics without leaving the page.
- Filter albums by artist, genre, decade or what differs, or by everything except what you untick, then preview every change, file by file.
- Each file is backed up first and checked afterward, and a batch can be undone.
- Progress bars show what is running and what is waiting.

**Keeping up with new music**

- New albums are scanned a couple of minutes after you add them, and again each night.
- A scan tells you which albums need unify and which need tags. It changes nothing.
- A log keeps track of everything TaggerFin did.

![Filtering albums under Write tags](docs/filters.png)

**On your phone**

<p>
  <img src="docs/phone-genres.png" width="32%" alt="Unify › Genres on a phone">
  <img src="docs/phone-chooser.png" width="32%" alt="Choosing genres on a phone">
  <img src="docs/phone-filters.png" width="32%" alt="The filter menu on a phone">
</p>

## What it changes

| | |
|---|---|
| Album artists and genres in Jellyfin | Yes, after you press **Apply** |
| Albums you add later | Your rules are applied after each library scan. You can turn this off. |
| Existing `album.nfo` files | Their album artist and genre lines only. You can turn this off. |
| Music files | Only if you turn on **Write tags** |
| The artist credit on songs | Only if you write **Write tags › Other fields** with *Artist* ticked (it is by default) |

## Install

You need Jellyfin 12.4, and podman or docker to build the plugin.

1. Build it:

   ```bash
   git clone https://github.com/latentsorceress/jellyfin-plugin-taggerfin.git
   cd jellyfin-plugin-taggerfin
   ./build.sh
   ```

2. Copy the `dist/TaggerFin_<version>` folder into the `plugins` folder inside Jellyfin's config folder. When
   upgrading, remove the older `TaggerFin_*` folder.
3. Restart Jellyfin.
4. Open **Dashboard › Plugins › TaggerFin**.

## First steps

1. Under **Unify › Album artists**, press **Preview**. The first time is slow, because MusicBrainz allows one request a second.
   A large library can take hours; later runs only look up new artists.
2. Press **Ignore** on any rename you don't want, or press **Custom name…** to pick another name.
3. Press **Apply**.
4. Do the same under **Unify › Genres**. *All artists* shows everyone, with their suggestions.

Changed your mind? Run **Undo last TaggerFin run** under **Dashboard › Scheduled Tasks**.

## More

The [guide](docs/guide.md) covers every setting, how names are matched, rules and genre mapping, writing tags, undo,
troubleshooting and the API.

## Privacy

TaggerFin sends MusicBrainz the MusicBrainz IDs of your album artists, and nothing else about your library. If you
choose Discogs as the source for names, it also looks artists up there. Answers are cached on your server.

## Development

`./build.sh` runs the tests and builds the plugin in a container, so you don't need .NET installed. The code layout is
at the end of the [guide](docs/guide.md#project-layout).

TaggerFin is an independent project, not affiliated with Jellyfin, MusicBrainz or Discogs.

## Support

If TaggerFin is useful to you, you can [buy me a coffee on Ko-fi](https://ko-fi.com/latentsorceress).
