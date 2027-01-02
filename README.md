# Solfin

A personal fork of the [Jellyfin](https://github.com/jellyfin/jellyfin) media server, based on **Jellyfin 12.4**. It adds performance and quality-of-life changes, plus a set of optional features that an administrator can switch on or off. It is not affiliated with or endorsed by the Jellyfin project.

The web client lives in a separate repository: [Solfin-web](https://github.com/jt-ito/Solfin-web). Both are meant to be used together.

## What's different from stock Jellyfin 12.4

**Subtitles and fonts**
- An **Extract Subtitles** scheduled task (Dashboard → Scheduled Tasks → Advanced) that pulls out text subtitle tracks ahead of time, at low priority, skipping files where extraction can't help.
- Optionally runs after every library scan. **Off by default.** Turn it on under Dashboard → Libraries → Display.
- Embedded fonts are extracted in one batch, which removes the long wait for styled subtitles the first time an anime episode plays.

**Scanning**
- Per-stage timing logs for library scans, so slow stages are easy to find.
- An optional scan-time warning for videos whose audio or video stream ends well before the rest of the file (cut-off downloads, bad remuxes). **Off by default.** Log output only. Turn it on under Dashboard → Libraries → Display.

**Watch history**
- A per-user setting to **not save watch history**: playback start, progress and finish are not recorded, so nothing reaches Continue Watching, Next Up or played status.
- `DELETE UserItems/WatchHistory` clears a user's history, either only resume points (`continueWatchingOnly=true`) or everything. Favorites and ratings are kept. Users can clear their own; administrators can clear anyone's.

**Features page** (Dashboard → Features)
- One switch per Solfin feature: account switcher, Catch Up, random title, poster badges, activity feed, bookmarks, detected-segment tag, hidden content, private libraries, link badges, external ratings, where to watch, TMDb reviews, Seerr and downloads (Sonarr/Radarr).
- Three presets: **Jellyfin** (everything off, like stock), **Solfin** (everything on) and **Auto-detect**, which turns on what the server is set up for. Adjust any single feature after picking one. The clients read these settings, so a switched-off feature disappears for everyone.

**Intro and credits detection**
- Finds intros and credits automatically and offers them as media segments, so the skip buttons work without a plugin. A report and a re-analyse action are available for troubleshooting.

**For your users** (each can be switched off on the Features page)
- Hidden content (with an optional PIN) and private libraries, kept per user.
- A household activity feed, per-user bookmarks, Catch Up, and a random-title button.
- Seerr search results so users can request titles, and Sonarr/Radarr links and a downloads page for administrators.
- External ratings (MDBList), where to watch and reviews (TMDb), and search aliases.
- Extra menu links and a pause screen for everyone on the server (Dashboard → General).

**Maintenance mode**
- Put the server in maintenance with a message, an end time or a schedule, optionally locking out non-administrators.

**Playback reliability**
- Fixes for resuming after a long pause and for seeking, including recovery from a stalled transcode.

**Performance and stability**
- Limits for parallel library-scan work and parallel image encoding (Dashboard → General → Performance).
- A startup fix for a dependency cycle between the transcode manager and the trickplay and chapter managers.

**Built-in PostgreSQL**
- The server ships its own PostgreSQL (in `postgres/` next to the server) and starts and stops it itself, so nothing needs installing. New servers use it from the start.
- A server with an existing SQLite `jellyfin.db` moves over by itself at the next start: every table is copied into a new database, each row is compared with the original, and only then is the switch made. The old file is kept as `jellyfin.db.migrated-to-postgres`. If anything fails the server stays on SQLite (three tries, then it stops trying until `postgres-upgrade-attempts.txt` is deleted).
- To stay on SQLite, set `<KeepSqlite>true</KeepSqlite>` in `config/database.xml`. PostgreSQL will not run as root, so a server started as root stays on SQLite.
- The Docker image therefore runs the server as user `PUID` and group `PGID` (1000 unless set), and gives `/config` and `/cache` to that user at start. That user must be able to read your media. Set `PUID`/`PGID` rather than `user:`.
- Its data lives in `data/postgres`, on port 54329 (localhost only).

## Archive instead of deleting

Off by default (Dashboard > General > Archiving). Deleting a movie, episode, season or series swaps the video files for tiny placeholders: the disk space is freed, while the titles, artwork and watch history stay, marked "Archived". Deleting an archived title again removes it. Putting the file back under the same name restores it at the next library scan. This is not a backup.

The idea comes from [jellyfin-archive-on-delete](https://github.com/thatsage/jellyfin-archive-on-delete); this is a separate implementation.

## Downloads

Each [release](https://github.com/jt-ito/Solfin/releases) has builds with the web client and Jellyfin's ffmpeg included:

| | Installer | Portable |
|---|---|---|
| Windows (x64) | `toridame-<version>-win-x64-setup.exe` | `...-win-x64-portable.zip` |
| macOS (Apple Silicon, Intel) | `toridame-<version>-osx-<arch>.dmg` | `...-osx-<arch>-portable.tar.gz` |
| Linux (x64, arm64) | `toridame_<version>_<arch>.deb` (runs as the `toridame` service) | `...-linux-<arch>-portable.tar.gz` |

Portable builds keep all their data in their own folder (start with `run.cmd` or `run.sh`). The macOS app is not notarized, so the first time, right-click it and choose Open. The default port is 8096.

## Building

Requires the .NET 10 SDK.

```bash
dotnet build
dotnet test
```

Self-contained Linux build:

```bash
dotnet publish Jellyfin.Server/Jellyfin.Server.csproj -c Release -r linux-x64 --self-contained -o publish
```

The server needs the built web client next to it. Build [Solfin-web](https://github.com/jt-ito/Solfin-web) and point the server at its `dist` folder with `--webdir`, or place it in a `jellyfin-web` folder beside the `jellyfin` executable.

## Running

The server listens on its usual port (8096) unless you change it. Transcoding needs ffmpeg; [jellyfin-ffmpeg](https://github.com/jellyfin/jellyfin-ffmpeg) is recommended.

**Do not point this at your real Jellyfin data or config folders.** This fork upgrades the database in ways an older server may not read back. Use a separate data directory while testing.

## Staying close to upstream

The history starts from an unmodified Jellyfin 12.4 snapshot, followed by this fork's changes, so `git diff` between the first two commits shows exactly what changed. The original repository is available as the `upstream` remote. The history is not shared with upstream's, so moving to a newer Jellyfin release means re-applying these changes rather than a plain merge.

## License

GPL-2.0, as for Jellyfin. See [LICENSE](LICENSE). Jellyfin is a trademark of its respective owners.

The Solfin name and icon are not Jellyfin's. The icon is modified from the [Jellyfin](https://jellyfin.org) icon (center shape replaced with a setting sun, colors changed) and is licensed under [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/).
