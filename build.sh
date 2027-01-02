#!/usr/bin/env bash
# Builds the plugin in a .NET 10 SDK container and lays it out as Jellyfin expects:
#   dist/TaggerFin_<version>/{Jellyfin.Plugin.TaggerFin.dll,meta.json}  and a zip of it.
set -euo pipefail
cd "$(dirname "$0")"
VERSION=1.8.0.0
ENGINE=$(command -v podman || command -v docker)
"$ENGINE" run --rm -v "$PWD":/w:Z -w /w mcr.microsoft.com/dotnet/sdk:10.0 bash -c '
  set -e
  dotnet test -c Release TaggerFin.slnx --nologo -v q
  dotnet publish src/Jellyfin.Plugin.TaggerFin -c Release -o /w/dist/publish --nologo -v q'
OUT="dist/TaggerFin_${VERSION}"
rm -rf "$OUT" && mkdir -p "$OUT"
cp dist/publish/Jellyfin.Plugin.TaggerFin.dll dist/publish/TagLibSharp.dll "$OUT/"
cat > "$OUT/meta.json" <<JSON
{
  "category": "Metadata",
  "changelog": "Tidier page: Unify (overview, album artists, genres, look-alikes), Write tags, Rules, Log, Settings. Write tags: progress bars for scans, writes and undos, with a queue; scans run beside writes. Action log. A scan finds what needs unify and what needs tags; it runs every night and after music is added. Write tags › Other fields: Select all, and every field ticked by default. MusicBrainz top two genres suggested per artist. Filter menu on Write tags. Library genre suggestions as you type. Tables scroll sideways on phones. Settings › Storage: delete preview reports and old undo records. Genre suggestions in the chooser (MusicBrainz, similar artists) and genre autocomplete. Purge tag backups per batch or all. Look-alikes Merge applies the merge. Bad genres are never written to files. Write tags: browse and preview without a full scan (each page is read as you open it), also with writing off. Renamed to TaggerFin. Write tags tab (album artist & genres; other fields incl. Artist and cover), with file scan, previews, backups and Undo. Genres sub-tabs with targeted Apply. Genre fixes for joined and number-only genres, with flags. Optional Discogs names.",
  "description": "Gives every artist credit the artist's canonical MusicBrainz name, so per-album spellings collapse into one artist. Database only; never writes music or NFO files. Dry run by default, with an undo task.",
  "guid": "731592f0-6ec6-407b-a725-2550019fde9a",
  "name": "TaggerFin",
  "overview": "Unify artist names from MusicBrainz",
  "owner": "local",
  "targetAbi": "12.4.0.0",
  "timestamp": "$(date -u +%Y-%m-%dT%H:%M:%S.0000000Z)",
  "version": "${VERSION}",
  "status": "Active",
  "autoUpdate": false,
  "assemblies": []
}
JSON
(cd dist && rm -f "taggerfin_${VERSION}.zip" && cd "TaggerFin_${VERSION}" && zip -q "../taggerfin_${VERSION}.zip" ./*)
ls -la "$OUT"
