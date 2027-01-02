#!/usr/bin/env bash
# Builds the plugin in a .NET 10 SDK container and lays it out as Jellyfin expects:
#   dist/TaggerFin_<version>/{Jellyfin.Plugin.TaggerFin.dll,meta.json}  and a zip of it.
set -euo pipefail
cd "$(dirname "$0")"
VERSION=1.9.0.0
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
  "changelog": "Ignore a rename or an artist's genres to take it out of the lists. Everything ignored is under Unify, in Ignored, where you can restore it. Previews and applies wait in line instead of being refused while another is going. Under Write tags, filters can select all or invert, and Find searches for metadata and lyrics.",
  "description": "Gives every album artist one name, from MusicBrainz or your own rules, and tidies genres. Can copy the result into your music files, which is off by default. You preview every change, and can undo it.",
  "guid": "731592f0-6ec6-407b-a725-2550019fde9a",
  "name": "TaggerFin",
  "overview": "One name per artist, tidy genres, and matching file tags",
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
