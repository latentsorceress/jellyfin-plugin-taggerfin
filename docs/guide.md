# TaggerFin guide

Everything TaggerFin does, in detail. For an introduction and how to install it, see the
[README](../README.md).

## Contents

- [Why](#why)
- [What it changes](#what-it-changes)
- [How a name is matched](#how-a-name-is-matched)
- [Install](#install)
- [First run, step by step](#first-run-step-by-step)
- [The settings page](#the-settings-page)
- [Settings](#settings)
- [Manual rules](#manual-rules)
- [Genre mapping](#genre-mapping)
- [Write tags](#write-tags)
- [Discogs names](#discogs-names)
- [Reading the report](#reading-the-report)
- [Undo](#undo)
- [When it runs](#when-it-runs)
- [MusicBrainz and speed](#musicbrainz-and-speed)
- [Files it keeps](#files-it-keeps)
- [Troubleshooting](#troubleshooting)
- [Build from source](#build-from-source)
- [Uninstall](#uninstall)
- [Project layout](#project-layout)

---

## Why

MusicBrainz credits an artist differently from release to release: the band's name at the time, a
stylised spelling, a translation. Taggers like beets and Picard copy each release's credit into the
album-artist tag, so one band ends up as several artists in Jellyfin, each with a few albums.

Fixing that in the files means rewriting tags across the whole library, and a mistake there damages
the files themselves. This plugin fixes the names in Jellyfin instead: the artist's own MusicBrainz
name wins over whatever each album says.

## What it changes

| Field | Changed? |
|---|---|
| Album artist of **albums** | Yes: set to the artist's MusicBrainz name |
| Album artist of **songs** | Yes: set to their album's album artist, when the album has exactly one (setting *Songs take their album's album artist*) |
| **Artist** field of songs ("feat." credits etc.) | **Never by Unify**: the code refuses to plan such a change. In music files, only by *Write tags › Other fields*, if you tick **Artist**. |
| Genres | From *Apply* under *Unify › Genres* (all, or one artist); your genre rules and [genre mapping](#genre-mapping) also reach new albums after each scan. Artist-page genres only with *Use the artist page's genres* on. |
| `album.nfo` files | The `<albumartist>` and `<genre>` lines of files that already exist, when *Update album.nfo files* is on. Everything else in them is kept; the old file is kept for Undo. No new NFO files are made. |
| Music files | Only by [Write tags](#write-tags), which is off until you turn it on |
| `artist.nfo`, images | **Never** |

Jellyfin itself is told about changes as a metadata *import*, so its own NFO savers don't rewrite your
NFO files; the plugin edits only the lines it owns. Jellyfin reads `album.nfo` before the tags, which is
why updating it keeps the names through a *Refresh metadata*.

When a run renames album artists, Jellyfin's artist pages follow: the page for the unified name is
created straight away, and pages for old spellings that no longer have albums disappear at the next
library scan.

## How a name is matched

For every album artist credit, the plugin tries these in order and stops at the first that answers:

1. **Your manual rules.** See [Manual rules](#manual-rules).
2. **The album's MusicBrainz artist ID.** If the album has exactly one album artist and its tags carry
   a MusicBrainz album-artist ID, the artist with that ID wins, however the credit is spelled.
3. **The name.** The credit is reduced to a *key*: lower case, accents removed, punctuation and spaces
   dropped, a leading "The" dropped, `&` and `+` read as "and", and `ə` read as `e`. So
   `(hed) pe`, `(HED) P.E.` and `Hed PE` all become `hedpe`. If that key matches exactly one artist's
   MusicBrainz name, that artist wins.
4. **MusicBrainz aliases.** MusicBrainz lists other names for most artists; `(həd) p.e.` has 15. If the
   key matches exactly one artist's alias, that artist wins. (Setting *Match MusicBrainz aliases*.)

If nothing matches, the credit is left as it is.

**Never guesses between two artists.** If a key fits two different MusicBrainz artists (Alice Cooper
the band and Alice Cooper the singer), the name is left alone and listed in the report. A manual rule
settles it.

**One mis-tagged album doesn't spread.** An album's own MusicBrainz ID decides that album (step 2),
but the spelling on it only carries over to *other* albums when MusicBrainz lists that spelling as a
name or alias of the same artist. So an album credited to "Nobuo Uematsu" that carries the ID of his
side project changes only itself, not every Nobuo Uematsu album. Track-artist tags are never used as
evidence at all.

**English names.** When an artist's MusicBrainz name isn't in Latin script (`久石譲`), the plugin uses
the artist's English alias instead (`Joe Hisaishi`). (Setting *Prefer English names*.)

**Merged artists.** If MusicBrainz has merged two artist entries, both IDs lead to the surviving artist.

## Install

1. Build it (see [Build from source](#build-from-source)), or take the folder `dist/TaggerFin_1.9.0.0`.
2. Copy that folder into Jellyfin's `plugins` folder:

   ```bash
   cp -r "dist/TaggerFin_1.9.0.0" /path/to/jellyfin/config/plugins/
   ```

   When upgrading, remove the older `TaggerFin_*` folder so only one version is there.
3. Restart Jellyfin.

   **Upgrading from an older name** (*Artist Unify* up to 1.3, *TaggerBrainz* 1.4–1.5): delete the
   old `Artist Unify_*` or `TaggerBrainz_*` folder, and copy its data folder
   (`plugins/Jellyfin.Plugin.ArtistUnify/` or `plugins/Jellyfin.Plugin.TaggerBrainz/`) to
   `plugins/Jellyfin.Plugin.TaggerFin/`, and its settings file in `plugins/configurations/` to
   `Jellyfin.Plugin.TaggerFin.xml`. That keeps your rules, ignored changes, caches, journals and NFO backups
   (so Undo still reaches old runs). The plugin ID is unchanged.
4. Check it loaded: **Dashboard › Plugins › My Plugins** lists *TaggerFin*, and
   Jellyfin's log shows `Loaded plugin: "TaggerFin"`.

## First run, step by step

1. Open **Dashboard › Plugins › My Plugins › TaggerFin**. It opens on **Unify**; go to **Album artists** there.
2. Press **Preview**. Nothing changes; the plugin works out the renames. The first preview is slow
   (see [MusicBrainz and speed](#musicbrainz-and-speed)); progress shows at the top of the page.
3. Go through the list and press **Ignore** on the renames you don't want. They move to **Ignored**.
   Use the search box to find things.
4. For a different name than MusicBrainz's, press **Custom name…** on that row and type the name you
   want, or press **Keep old spelling**. That saves a [manual rule](#manual-rules) and adds its renames
   to the list.
5. Press **Apply**. That renames album artists in Jellyfin, except the ignored ones.
6. Optionally do the same under **Unify › Genres**. Press **Choose genres…** on an artist to pick their
   genres from those already on their albums.
7. Untick **Dry run** under **Settings** if you want the automatic runs after each library scan
   to keep re-applying the names everywhere. (With it ticked, they refresh the report and apply only
   to newly added albums.)
8. If anything looks wrong, run **Undo last TaggerFin run** (see [Undo](#undo)).

## The settings page

Five sections: **Unify**, **Write tags**, **Rules**, **Log** and **Settings**. Anything running shows
above them all, with a progress bar.

### Unify

Changes names and genres in Jellyfin. It has five parts; a number in brackets says how much there is to do.

#### Overview

The albums whose album artist or genres TaggerFin would change, as of the last scan. *Scan* checks again and
changes nothing; *Fix names* and *Fix genres* open the lists below.

#### Album artists

Every rename the last album-artist run found:

| Apply | Old spelling | Becomes | How it matched | Credits | |
|---|---|---|---|---|---|
| ☑ | Tarja Turunen | Tarja | Name | 149 | Custom name… |

**Write NFO files** puts the album artists Jellyfin has now into every existing
`album.nfo` (and genres for artists with a genre rule, or for everyone when genres are included in
automatic runs). Use it once for changes applied earlier. Afterwards, the *album.nfo* column
under Write tags is refreshed for those albums without a full file scan.

#### Genres

Three views let you work in batches: **Not done** (no genres chosen,
but the artist page or mapping would change something), **Chosen, not applied** (you chose genres
and some albums don't have them yet) and **Applied** (chosen, and every album has them), plus *All
artists*. **Apply in a view applies only the artists in it** (and in your search).
Each row is one album artist, with the genres their albums and songs would get (from your genre rule,
marked *Your choice*, or else from the artist's Jellyfin page), the genres on their albums now with
how many albums have each, and how many albums and songs would change. **Choose genres…** opens a list of
every genre on that artist's albums, most common first, with a box each; tick the ones you want,
add any other, and *Save*. That makes a genre rule and runs a preview. *Use the artist page's
genres* removes the rule.

**MusicBrainz's top two.** Until you choose genres for an artist, their row shows the
two genres MusicBrainz's community votes for most, cleaned up by your genre settings and mapping (so
the mapping can add a third, like *Metal* for *Death Metal*). **Use these** saves them as your choice;
*Choose genres…* opens with the same ones ticked. Nothing changes in Jellyfin until you *Apply*.

**Genre suggestions.** The *Choose genres…* window suggests genres to add, each with its reason:
the artist's **MusicBrainz** community genres (most-voted first, cleaned up by your genre settings
and mapping, and spelled the way your library spells them), and genres that **similar artists** in
your library have (artists sharing at least half of this one's more specific genres, since the library's six broadest,
like *Rock* or *Metal*, don't count; shown when at least three of them have it, e.g. *"3 of 15
similar artists"*). Click one to add it, ticked; whatever your mapping adds to it comes along too. The *Add
another genre* box lists the genres already in your library, most used first, and narrows as you type.

#### Look-alikes

Album artist names that Jellyfin keeps as separate artists
although they look like one: *same* (equal apart from case, accents, punctuation or spaces, such as
*Charli XCX* / *Charli xcx* or *Static-X* / *Static‐X* with a typographic hyphen) and *near* (a letter
or two apart in names of six letters or more, such as *Sabaton* / *Sabbaton*; check these, they can be
different artists; names differing only in a digit, like *blink-182* / *blink-183*, are not paired).
Each shows its album counts; **Merge into this** (after a confirm) does the whole merge: it saves the manual rules
that turn the other spellings into that one (so new albums follow), restores those renames if you had
ignored them, and applies just those renames now, NFO files included. Undo can put it back.

#### Ignored

Everything you pressed **Ignore** on: renames, and artists whose genres are left alone. Every run leaves
these as they are, and they don't count as needing unify. **Restore** puts one back in its list. Saving a
rule for the same rename, or choosing genres for the artist, restores it too.

#### Working with the lists

Both lists (*Album artists* and *Genres*) work the same way:

- **Custom name…** (*Album artists* only) opens a small dialog filled in from that row: the old spelling,
  and MusicBrainz's name for you to change. A **drop-down of the names your rules already use** lets
  another spelling join an existing one (pick `(hed) p.e.` for `(hed) Planet Earth`), and the name box
  suggests every album artist as you type. **Save rule** saves what you typed; **Keep old spelling**
  saves a rule that keeps the name as it is. Either way a preview runs straight after, so the list
  shows the rule's renames (they show *Manual*); press *Apply* to make them.
- **Ignore** moves a row to *Ignored*. That is saved at once, and every later run, manual or automatic,
  leaves that rename (or that artist's genres) alone. **Ignore all** does it for every row in the list
  that matches your search, on every page.
- **Preview** reruns that list's part in dry-run mode and refreshes the list. **Apply** runs it for
  real, after asking. Each list's runs cover only that list: *Apply* on *Album artists* never touches
  genres, and *Apply* on *Genres* never renames anyone.
- **Paging**: 20 rows a page by default (10, 50 or 100 on request), with first/previous/next/last.
- **Search** matches names loosely (the same key as the matching, so `hed pe` finds `(həd) p.e.`), and
  under *Genres* also genre names.
- The line above the list says when the list was made and whether that run was a preview or applied.

### Write tags

Copies what Jellyfin has into your music files. See [Write tags](#write-tags).

### Rules

Three parts.
- *Album artist rules*: your [manual rules](#manual-rules), as a **Table** (20 a page, search, *Edit*,
  *Delete*, a form to add one) or in the **Text editor**: a large code editor with line numbers, the
  current line highlighted, notes (`#`) dimmed, Tab for indent and Ctrl+S to save. Each line is
  checked as you type; a bad line turns its number red and is listed below with the reason (click
  it to jump there). Saving is refused until every line is a rule, a note or blank.
- *Genre rules*: one row per artist you chose genres for, with *Edit* (the same chooser) and
  *Delete*, and a box to start one for any album artist.
- *Genre mapping*: renames and additions for genre names. See [Genre mapping](#genre-mapping).

### Log

What TaggerFin did, newest first: scans, previews, applies, writes, undos and purges, with the result
and, for writes, every album. It keeps the last 500 or so.

### Settings

**Automatic runs**

| Setting | Default | What it does |
|---|---|---|
| **Dry run** | on | Only writes a report and a list of planned changes. Nothing in the library changes. |
| **Run after every library scan** | on | Runs at the end of each library scan. A scan reads the files' tags back in and would bring old spellings back; this re-applies the names. With dry run on, it refreshes the report (and applies to new albums, below). |
| **Apply to new albums automatically** | on | After each library scan, albums Jellyfin added since the previous scan (and their songs) get your rules and genre rules, minus what you ignored, straight away, even with dry run on. Existing albums still change only when you press Apply. These changes get their own journal (`run-…-newalbums.json`), so Undo can take back just them. The first scan after installing only sets the starting point. |
| **Scan new music files when they are added** | on | Finds which new albums need unify and which need tags (changes nothing), about two minutes after the last song is added. See [When it runs](#when-it-runs). |
| **Update album.nfo files** | on | When a run changes an album, its existing `album.nfo` gets the new `<albumartist>` (and `<genre>`) lines. The old file is copied to `nfo-backups/` first, and Undo puts it back. |

**Artist names**

| Setting | Default | What it does |
|---|---|---|
| **Artist name source** | MusicBrainz | Where names come from. See [Discogs names](#discogs-names). |
| **Prefer English names** | on | Uses the English alias when MusicBrainz's main name isn't in Latin script. |
| **Match MusicBrainz aliases** | on | Step 4 of the matching. Turn it off to match only on IDs, main names and your rules. |
| **Skip unknowns** | on | Never renames to or from placeholder artists (`[unknown]`, `[no artist]`, `Unknown Artist`, an empty name…), and never sets a genre list made only of placeholders (`Unknown`, `Other`…). A band whose name starts with "The" (The Unknown) is never treated as a placeholder. |
| **Songs take their album's album artist** | on | Each song on an album with **one** album artist gets exactly that album artist, so the album never shows two. Albums Jellyfin lists under several album artists (soundtracks, splits) are left song by song. Only the album artist is copied; a song's **Artist** field is never touched. Songs not inside an album keep their own (unified) album artist. |

**Genres**

| Setting | Default | What it does |
|---|---|---|
| **Capitalise lower-case genres** | on | A genre written all in lower case gets capitals: *melodic death metal* → *Melodic Death Metal*, *post-punk* → *Post-Punk*. Genres with any capital already (*J-Pop*, *EBM*) are left alone. A rename in the genre mapping wins. |
| **Split genres joined into one** | on | *Rock; Metal* or *Rock\|Pop* becomes separate genres. Only `;` and `\|` split. |
| **Fix genres that are only a number** | on | Old ID3 codes such as *17* become their name (*Rock*); a number that isn't a known code is dropped. |
| **Use the artist page's genres** | on | Replace each album's own genres with those on its album artist's Jellyfin page (unless you chose genres for that artist), with the [genre mapping](#genre-mapping) applied. Off, albums keep their own genres, with the mapping applied. |
| **Artist page genres in automatic runs** | off | With *Use the artist page's genres* on, runs after a library scan also apply the artist page's genres. Your genre rules and genre mapping reach automatic runs either way. This fights any other tool that manages genres (such as a beets genre job). |

**MusicBrainz and Discogs**

| Setting | Default | What it does |
|---|---|---|
| **MusicBrainz server** | `https://musicbrainz.org` | Point it at a mirror if you run one. |
| **Delay between MusicBrainz requests** | 1100 ms | The public server allows one request a second. Lower it only for your own mirror. |
| **Discogs token** | none | Lets TaggerFin search Discogs by name, and raises the request limit. |
| **Delay between Discogs requests** | 2500 ms | 1000 ms is fine with a token. |
| **Reuse fetched artists for** | 30 days | How long a MusicBrainz answer is cached before it is fetched again. |

## Manual rules

A rule says: *whenever an album artist is spelled like this, call it that*.

```
old spelling => Name to show
```

- **The left side matches loosely**, with the same key as step 3 of the matching: case, accents,
  punctuation, spaces and a leading "The" don't matter. `hed pe` covers `(hed) pe`, `(HED) P.E.`,
  `Hed PE` and `(həd) p.e.`.
- **The right side is used exactly** as typed.
- **Rules win over everything**, including MusicBrainz's name and the IDs in your tags.
- **A rule covers the whole artist.** If MusicBrainz knows the spelling on the left, every other spelling
  of that same artist follows the rule too. `Charli XCX => Charli XCX` also turns `Charli xcx` into
  `Charli XCX`, which is how to reverse MusicBrainz's own casing.
- **One rule per spelling.** Adding a rule whose left side catches the same names as an existing one
  replaces it.
- **Saving fills the Apply list.** Adding, editing or saving rules (table, *Custom name…*, text
  editor) runs a preview, so *Unify › Album artists* lists the rule's renames, ticked. Nothing changes
  until you press *Apply* (all, or per row). Deleting a rule changes nothing by itself; names it
  already set stay until you change them.

Three ways to make one:

1. **Custom name…** on a row under *Unify › Album artists*: the quickest, filled in for you, with a
   drop-down of names your rules already use.
2. The form at the top of **Rules**: type both sides and press *Add rule* (or Enter).
3. **Edit** under *Rules*, to change either side of an existing rule.
4. The **Text editor** under *Rules*, to write or paste many at once.

The **How manual rules work** link under Rules explains this in a pop-up.

**To keep a spelling** MusicBrainz disagrees with, put the same name on both sides. That is what
*Keep old spelling* does.

Examples:

| Old spelling | Becomes | Why |
|---|---|---|
| Capture the Crown | Capture the Crown | MusicBrainz now calls the band "Capture"; keep the old name |
| Tarja Turunen | Tarja Turunen | Keep the full name rather than MusicBrainz's "Tarja" |
| hed pe | (hed) p.e. | A plain `e` instead of the `ə` |

Rules are kept in the plugin's settings file as plain lines, `old spelling => Name to show`. Lines
starting with `#` are notes; the table and the text editor both keep them.

**Genre rules** are separate: *artist => these genres*, made with *Choose genres…* (*Unify › Genres*) or under
*Rules › Genre rules*. The artist is matched exactly as Jellyfin shows the album artist,
after the album artist rules have done their work. A genre rule wins over the artist page's genres and
is never treated as a placeholder by *Skip unknowns*.

## Genre mapping

Rules for genre *names*, applied to every album and song whose genres TaggerFin handles. On the
**Rules › Genre mapping**, in the same code editor as album artist rules:

```
# rename: these genres, in any case, become that
metal => Metal
hip hop, hiphop => Hip-Hop

# add: any genre with one of these words also gets the genre after +
melodic, death, black, thrash, doom => +Metal
grunge, alternative => +Rock
```

- **Rename** (`old, old => New`): the left side is whole genre names, matched in any case. Use it
  for casing (`metal => Metal`) and for merging spellings.
- **Add** (`word, word => +Genre`): if any of the album's genres contains one of those **whole
  words**, the album also gets that genre. `death` catches *Melodic Death Metal* and *Death Metal*,
  but not *Deathcore*; list `deathcore` too if you want it. Additions see what earlier lines added,
  so `doom => +Metal` followed by `metal => +Rock` gives a doom album both.
- **Order:** renames, then *Capitalise lower-case genres* (Settings), then additions. A genre is
  never listed twice.
- Next to the editor is every genre on your albums, with album counts and what the mapping turns it
  into (green). Click a genre to add a rename line for it. **Try it** shows the result for any
  genres you type, using the unsaved text.
- **Save** checks every line (bad ones are refused and marked red) and runs a Genres preview, so
  *Unify › Genres* lists what the mapping changes, ticked. Press **Apply** there (all, or per row), or
  ignore artists you don't want. New albums get the mapping automatically after each scan.
- **In *Choose genres…*,** ticking a genre the mapping covers adds the mapped genre to the same list,
  ticked and marked *from rule* (tick *Melodic Death Metal* and *Metal* appears). Untick it if you
  don't want it. What you save there is final: the mapping is not applied again on top.

The mapping is applied to albums' own genres and to the artist page's genres (with *Use the artist
page's genres* on), but not on top of genres you picked yourself in *Choose genres…*.

### Bad genre tags

Two fixes, both on by default in Settings, clean up genres before the mapping runs:

- **Split genres joined into one**: `Rock; Metal; Pop` or `Rock|Pop`, read by Jellyfin as one genre,
  becomes three. Only `;` and `|` split, so *R&B* and Discogs-style *Folk, World, & Country* stay whole.
- **Fix genres that are only a number**: old ID3v1 codes such as `17` or `(17)` become their name
  (*Rock*); a number that isn't a known code is dropped.

The genre list beside the mapping editor flags genres that look wrong, with the reason: only a
number, several genres in one, very long, stray punctuation, or the same genre in another case
(*metal* and *Metal*). Tick **Problems only** to see just those, and click one to add a rename line.

## Write tags

The only part of TaggerFin that changes music files. It copies what **Jellyfin has now**, after your
rules, mappings and applies, into each file's own tags, so other players and taggers see the same
names. It is **off** until you tick *I understand this changes my music files* and press *Turn on
writing tags*; *Turn writing tags off* at the bottom turns it off again.

**Scan.** *Scan* looks at both halves and changes nothing:

- **Needs unify**: albums whose album artist or genres in Jellyfin TaggerFin would change. It also
  refreshes the lists under **Unify**, where you apply them. **Unify ›
  Overview** lists these albums.
- **Needs tags**: albums whose files differ from what Jellyfin has now, and in which fields, and whether
  `album.nfo` matches.

Unify first, then write tags, or the files get the old names. The album picker shows both per album, with
a view for each. You don't need it to browse: the picker works with writing turned off too, and each page
of 20 albums is read when you open it (only albums not read before), so the comparison fills in as
you go. *Scan* is for the totals and the *Needs tagging* and *Files already match* views, which
only cover albums read so far. Preview also works with writing off; only Write needs it on.

**What's going on.** Scans, writes and undos show at the top of the page, each with a progress bar. Writes
and undos go one at a time and wait in line. A scan runs beside them; the two are never in the same
album at once. You can cancel anything that is waiting and stop a scan, but a write that started always
finishes its batch. Restarting Jellyfin empties the queue.

**Two processes**, chosen at the top, tracked separately:

- **Album artist & genres**: exactly those two fields.
- **Other fields**: a separate batch for when Jellyfin has better data than the files. Every field
  is ticked to begin with; untick any you don't want, or use *Select all* to tick or clear them together:
  *Artist* (the performers, "feat." credits and all), *Cover art* (Jellyfin's album image, as the front
  cover; other pictures are kept), *Album title*, *Track title*, *Year*, *Track & disc numbers*.

**Each batch, step by step:**

1. **Pick albums**, up to 50. The picker shows *Needs tagging* by default (scanned, files differ, not
   written yet); also *Not written yet*, *Not scanned yet*, *Files already match* and *Written before*.
   **Filters** opens a menu beside the search: tick album artists, genres, decades, the fields that
   differ and the state of `album.nfo`. Ticks in one group widen it, and every group you use must match.
   *Select all* ticks a whole group, so you can untick what you don't want (untick *Metal* to see every album
   that isn't Metal). *None* clears it and *Invert* swaps what is ticked. With something typed in a group's
   search box, *Select all* and *None* take just what it finds.
   *Files differ in* and *album.nfo* only know albums read so far.
   **Find…** on an album searches for its metadata, or its songs' lyrics, with the providers Jellyfin has set up.
   *Use this* saves the result in Jellyfin, like Jellyfin's own *Identify* and lyrics search. *Undo last
   TaggerFin run* doesn't cover it.
2. **Preview**: every file that would change, with each field's value in the file (red) and in
   Jellyfin (green). Files that already match are skipped. A field Jellyfin has no value for is never
   written, so no tag is ever blanked. Genres that are obviously bad in Jellyfin (several joined into one with `;` or `|`,
   or only a number) are never written either: that file's genres are left as they are until the genre
   fixes or mapping have cleaned them up in Jellyfin. Formats the tag library can't read are listed and left alone.
3. **Write**: asked twice (a confirm with the counts, then type `WRITE`, in any case). For every file it:
   copies the file to the backup folder; writes only the chosen fields; re-reads the file and checks
   that the new values read back and that **nothing else changed** (other tags, MusicBrainz IDs, cover
   art, other pictures, audio length and format). If anything is off, the backup is copied back and the
   batch **stops** there.

**Albums are not written twice.** Once a process has written an album, the album leaves that
process's picker (see *Written before*; *Allow again* puts it back, e.g. after new rules). Albums are
never picked for you.

**Purge.** Each batch shows how much space its backups take; **Purge** deletes one batch's backups,
**Purge all backups** every batch's. The batch stays listed and its albums stay marked as written,
but it can no longer be undone.

**Backups and Undo.** Every changed file is copied to
`config/plugins/Jellyfin.Plugin.TaggerFin/tag-backups/<batch>/` first. Batches are listed with their
result; **Undo** copies a batch's files back byte for byte, except files that changed again since
(those are left alone and listed in the log). Backups are kept for the number of days you set (30 by
default) and then deleted with their batch, so Undo is possible until then. A batch only starts when
there is room for its backups plus 1 GB.

## Discogs names

Settings › **Artist name source** can be *Discogs* instead of *MusicBrainz* (the default). MusicBrainz
still works out **who** each artist is, since your tags carry MusicBrainz IDs; Discogs gives the
**name**, without the " (2)" numbers Discogs adds to artists who share a name. The Discogs artist is
found through the Discogs page MusicBrainz links to, or, if you set a **Discogs token**, by searching
the name (only an exact, single match counts). Artists Discogs doesn't know keep MusicBrainz's name.
Your manual rules still win over both.

Discogs allows 25 requests a minute without a token and 60 with one; the delay setting paces this.
The first Discogs run fetches every artist from MusicBrainz again (for the Discogs links) and then
from Discogs, so it is slow; answers are cached like MusicBrainz's (`discogs-artists.json`).

## Reading the report

The report is on the settings page (first 200 lines) and in full in `last-run-report.txt`. An example
(your numbers will differ):

```
TaggerFin, DRY RUN (nothing was changed), 2026-12-24 04:27
Library: 974 artists, 2484 albums, 33538 tracks.
MusicBrainz: 801 of 868 artist IDs resolved; 0 not found; 67 unreachable.
Would change 1501 fields. Turn off dry run to apply them.
Songs whose album artist differed from their album's, set to the album's: 12.
Per-item list: /config/plugins/Jellyfin.Plugin.TaggerFin/journal/dryrun-20261224-042741.json

Album artist renames (old spelling => artist's name, how it matched, credits):
  Aim To Head => Aim to Head   (Name, 587)
  Static-X => Static‐X   (MusicBrainzId, 75)
  ...
```

- **artist IDs resolved / not found / unreachable**: *not found* means MusicBrainz doesn't know an
  ID in your tags (often a deleted or mistyped ID). *Unreachable* means MusicBrainz was busy or offline;
  those are retried on the next run.
- **Renames** lists each old spelling, the name it becomes, how it matched
  (`Manual`, `MusicBrainzId`, `Name` or `Alias`) and how many album and song credits it touches.
- **Left alone, the name fits more than one MusicBrainz artist** lists names the plugin refused to
  guess. Add a manual rule if you want them changed.
- **Per-item list** is a JSON file with every planned change: item, field, value before, value after.

Spellings that look identical in the report sometimes differ in an invisible character: MusicBrainz
uses the typographic hyphen `‐` and apostrophe `’` where tags often have `-` and `'`. Those are real
duplicates in Jellyfin (two artist pages), and unifying them is the point.

## Undo

Every real run saves a journal of every field it changed, with the value before and after.

**Dashboard › Scheduled Tasks › Library › Undo last TaggerFin run** reads the newest real-run
journal and puts the old values back. It:

- only restores a field if it still holds what the run wrote, so anything changed since is left alone;
- puts back the `album.nfo` files that run changed, from `nfo-backups/` (a *Write NFO files* run is
  undone the same way);
- turns **Dry run** back on, so the next library scan doesn't redo what you just undid;
- renames the journal to `…undone.json`, so running it again undoes the run before that.

### Freeing space

Settings › **Storage** shows what the plugin keeps and lets you delete it:

- **Delete preview reports**: the per-item lists every preview writes (`journal/dryrun-*.json`). Undo
  never uses them; the newest is kept so the last report's link still works.
- **Undo records older than N days**: real runs' records (`journal/run-*.json`) and their album.nfo
  backups. Undo goes newest first, so the runs left can still be undone; the deleted ones can't.

Write tags backups have their own Purge buttons under *Write tags › Batches*.

## When it runs

- **After every library scan**, if that setting is on.
- **From the settings page**: *Preview* and *Apply* under Unify, or *Save and run the automatic run now*
  under Settings.
- **From Scheduled Tasks**: *TaggerFin: unify artist names* is the automatic run.
- **On a timer**, if you add a trigger to that task under Scheduled Tasks (none by default).

*TaggerFin: scan new music files* is a separate task that does the same as the *Scan* button,
and like it changes nothing. It runs:

- **about two minutes after songs are added** (a setting). It looks only at the albums those songs are in.
- **every night** at 3:00 by the server's clock, which in a container is often UTC (change or remove that
  under Scheduled Tasks). It reads only albums that are new or whose songs changed since they were last
  read, and checks the whole library for unify, since your rules may have changed. The first time, it
  reads every file.

It waits for a library scan or TaggerFin run to finish first.

Only one run happens at a time. Each *Preview* and *Apply* you press waits in line, and shows at the top of the
page until it is done; you can cancel one that is waiting, and stop a preview. An automatic run waits its turn too.
Restarting Jellyfin empties the line.

## MusicBrainz and speed

The plugin asks MusicBrainz about each album artist ID once, at most one request a second, which is
what the public server allows. It identifies itself as `JellyfinTaggerFin/1.0.0`, as MusicBrainz
asks. Answers are cached for 30 days.

- **First run:** about one artist a second at best. MusicBrainz also slows down clients sharing an
  IP address with other heavy users (Lidarr, Picard, beets, Jellyfin's own MusicBrainz lookups),
  answering "busy". The plugin waits and retries, so a large library can take hours the first time.
  The cache is saved every 25 artists, so an interrupted run keeps its progress.
- **Later runs:** minutes. Only new artists and cache entries older than 30 days are fetched.

## Files it keeps

All in the plugin's data folder, `config/plugins/Jellyfin.Plugin.TaggerFin/` under Jellyfin's
config folder:

| File | What it is |
|---|---|
| `musicbrainz-artists.json` | Cached MusicBrainz answers. Safe to delete; it is rebuilt (slowly). |
| `last-run-report.txt` | The full report of the last run. |
| `review-albumartists.json`, `review-genres.json` | The lists under *Unify › Album artists* and *Genres*. Rebuilt by every run of that kind. |
| `journal/dryrun-*.json` | What each dry run would have changed. Safe to delete. |
| `journal/run-*.json` | What each real run changed. **Keep these** if you may want to undo. |
| `journal/run-*.undone.json` | Runs that have been undone. |
| `journal/run-*-newalbums.json` | What the automatic run applied to newly added albums. |
| `nfo-backups/<run>/…` | The `album.nfo` files a run changed, as they were before. Undo copies them back. |
| `tag-backups/<batch>/` | Music files a Write tags batch changed, as they were before, and the batch's record. Deleted after the retention. |
| `actions.jsonl` | The action log. Safe to delete. |
| `needs-unify.json` | Which albums need unify. Safe to delete. |
| `tag-scan.json` | The last *Scan* result per album. Safe to delete. |
| `discogs-artists.json` | Cached Discogs names. Safe to delete. |

Settings, including what you ignored, are stored by Jellyfin in
`config/plugins/configurations/Jellyfin.Plugin.TaggerFin.xml`.

## Troubleshooting

**The plugin isn't listed.** Look under *My Plugins*, not *Catalog*, and hard-refresh the page
(Ctrl+Shift+R). Check Jellyfin's log for `TaggerFin`: a load error there names the problem. The
plugin needs Jellyfin 12.4.

**The first run is very slow.** That is MusicBrainz's rate limit; see
[MusicBrainz and speed](#musicbrainz-and-speed). The task's progress bar covers fetching up to 70%.

**Many artist IDs "unreachable".** MusicBrainz was busy. Run again later; only those are fetched.

**Old spellings came back.** A library scan or a *Refresh metadata* re-read the tags. Albums with an
updated `album.nfo` keep the new name; for the rest, keep *Run after every library scan* on, or run
the task again. (A manual refresh of one album doesn't
trigger the plugin; the next scan or run fixes it.)

**A rename is wrong.** Press *Ignore* on it, or press *Custom name…* and type the right name (or
*Keep old spelling*). To roll back a real run first, use *Undo*.

**An artist still has two pages.** Pages for old spellings go away at the next library scan.
If one stays, the report shows why: the name may be in *Left alone*, or its albums have no ID and
no matching name. A manual rule fixes either.

**Genres changed when I didn't expect it.** A new album came in and your genre mapping or a genre
rule applied to it, or *Artist page genres in automatic runs* is on. Turn it off,
then run *Undo* to put the genres back.

**An ignored rename still happened.** Ignoring counts from the next run. If a run was already going when you
ignored it, run *Undo* and then *Apply* again.

**Songs show several album artists ("Lady Gaga | Bradley Cooper").** Version 1.3 copied an album's
whole album-artist list onto its songs. 1.4 copies only a single album artist. Run *Undo* on the 1.3
run, then *Apply* again.

**An NFO file was not updated.** The report's *album.nfo files* line counts albums with no
`album.nfo` (left alone) and files that could not be read as XML (named in Jellyfin's log).

**Rules text won't save.** A line is not `old => new`, a note or blank, or two lines catch the same
spellings. The red line numbers and the list under the editor say which.

**An Apply says "Waiting".** Only one run happens at a time, including the automatic one after a library
scan. Yours starts when the ones before it are done; they are listed at the top of the page.

## Build from source

Needs only podman or docker; the build runs in Microsoft's .NET 10 SDK image.

```bash
./build.sh
```

This runs the unit tests, then leaves:

- `dist/TaggerFin_1.9.0.0/`: `Jellyfin.Plugin.TaggerFin.dll` and `meta.json`, ready to copy
  into Jellyfin's plugins folder;
- `dist/taggerfin_1.9.0.0.zip`: the same, zipped.

To bump the version, change it in `build.sh` and in the `.csproj` (`AssemblyVersion`, `FileVersion`).

## Uninstall

1. If you want the old names back, run *Undo last TaggerFin run* first, once per real run.
2. Delete the `TaggerFin_*` folder from Jellyfin's plugins folder and restart Jellyfin.
3. Optionally delete its data folder (`config/plugins/Jellyfin.Plugin.TaggerFin/`) and settings file
   (`config/plugins/configurations/Jellyfin.Plugin.TaggerFin.xml`).

Names already unified stay unified until the next library scan re-reads your tags.

## API

The settings page talks to a small API, for administrators only (Jellyfin's `RequiresElevation`
policy). You can use it with an admin API key too:

| Request | Does |
|---|---|
| `GET /TaggerFin/Review/AlbumArtists?page=1&pageSize=20&search=` | One page of proposed renames, without the ignored ones |
| `GET /TaggerFin/Review/Genres?…` | Same, for genres; `show` is `all`, `notdone`, `pending`, `applied`, `chosen` or `changes` |
| `GET /TaggerFin/Ignored?page=1&pageSize=20&search=` | One page of everything ignored |
| `POST /TaggerFin/Skip` | `{"Kind":"AlbumArtist","From":"…","To":"…","Skipped":true}` or `{"Kind":"Genre","Artist":"…","Skipped":true}` ignores a row; `false` restores it |
| `POST /TaggerFin/SkipAll` | `{"Kind":"Genre","Skipped":true,"Search":"","Show":"notdone"}` ignores every matching row; `false` restores every matching ignored one |
| `POST /TaggerFin/Run` | `{"Scope":"AlbumArtists"\|"Genres"\|"Automatic"\|"NfoFiles","Apply":false}` puts a run in the queue and returns its job |
| `GET /TaggerFin/Status` | Whether a run is going, its progress and its result |
| `GET /TaggerFin/Rules?page=1&pageSize=20&search=` | One page of manual rules |
| `POST /TaggerFin/Rules` | `{"Variant":"Tarja Turunen","Canonical":"Tarja Turunen","Replacing":null}` adds or replaces a rule; `Replacing` is the old left side when editing |
| `DELETE /TaggerFin/Rules?variant=…` | Deletes the rule that catches that spelling |
| `GET /TaggerFin/Rules/Text` | All album artist rules as text, notes included: `{"Text":"…"}` |
| `PUT /TaggerFin/Rules/Text` | Replaces them; 400 with `[{"Line":4,"Message":"…"}]` if a line is bad |
| `POST /TaggerFin/Rules/Check` | Checks rules text without saving; returns the same problem list |
| `GET /TaggerFin/GenreChoices` | Every genre rule, with the genres on the artist's albums |
| `GET /TaggerFin/GenreChoices/One?artist=…` | One album artist's genres, counted now, ready for the chooser |
| `GET/PUT /TaggerFin/GenreMap/Text`, `POST …/GenreMap/Check` | The genre mapping, like the rules text |
| `POST /TaggerFin/GenreMap/Try` | `{"Text":"…","Genres":["melodic death metal"]}` → the mapped genres |
| `GET /TaggerFin/Genres/All` | Every genre on an album, with album counts and what the mapping makes of it |
| `POST /TaggerFin/Tags/Scan`, `GET …/Tags/ScanSummary` | Scan (changes nothing) and its totals |
| `GET /TaggerFin/Tags/Albums?process=NamesGenres&show=needs` | The Write tags picker (`unify`, `needs`, `new`, `unscanned`, `insync`, `written`) |
| `POST /TaggerFin/Tags/Preview`, `POST …/Tags/Write` | `{"Process":"Other","Fields":["Cover"],"AlbumIds":[…],"Confirm":"WRITE"}`; Write needs writing on and `Confirm` |
| `GET /TaggerFin/Tags/Status`, `POST …/Tags/Cancel?id=…` | What is running, waiting and just finished; taking a waiting job out, or stopping a scan or preview |
| `GET /TaggerFin/Log?limit=50` | The action log, newest first |
| `GET /TaggerFin/Tags/Batches`, `POST …/Tags/Undo?batch=…` | Kept batches, and putting one back |
| `POST /TaggerFin/Tags/Purge?batch=…` | Delete a batch's backups (no `batch`: every batch's); no Undo after |
| `POST /TaggerFin/LookAlikes/Merge` | `{"Keep":"Aim To Head","Others":["Aim to Head"]}`: rules, restore, apply those renames |
| `POST /TaggerFin/GenreChoice` | `{"Artist":"Arch Enemy","Genres":["Melodic Death Metal"]}`; an empty list removes the rule |

## Project layout

```
src/Jellyfin.Plugin.TaggerFin/
  Plugin.cs                       plugin entry, settings page registration
  PluginServiceRegistrator.cs     registers the plugin's services
  Api/
    TaggerFinController.cs        the API behind the settings page
  Configuration/
    PluginConfiguration.cs        settings and their defaults
    configPage.html               the settings page
  MusicBrainz/
    MusicBrainzClient.cs          paced, cached artist lookups
  Discogs/
    DiscogsClient.cs              paced, cached artist names
  Unify/
    TagUnifier.cs                 reads the library, plans, applies, journals, undoes
    ArtistResolver.cs             name → artist matching
    NameNormalizer.cs             the loose comparison key
    LookAlikes.cs                 names that look like one artist
    GenreMap.cs                   genre renames, capitalising and additions
    RuleText.cs                   adds, edits, deletes and checks rules as text
    NfoWriter.cs                  edits <albumartist> and <genre> in album.nfo
    Review.cs                     review list types, run scopes, placeholder names
    UnifyNeeds.cs                 which albums need unify, as of the last scan
    ActionLog.cs                  the log
  Tagging/
    FileTagger.cs                 scan, preview, backup, write, check, undo
    TagFields.cs                  which fields each process writes; the after-write check
    TagQueue.cs                   what is running, waiting and done
  Tasks/
    UnifyArtistsTask.cs           "TaggerFin: unify artist names"
    ScanNewFilesTask.cs           "TaggerFin: scan new music files"
    UndoUnifyTask.cs              "Undo last TaggerFin run"
    UnifyAfterScan.cs             runs after each library scan
    ScanWhenMusicIsAdded.cs       starts the file scan after songs are added
tests/TaggerFin.Tests/            xUnit tests
build.sh                          container build and packaging
```
