<div align="center">

<img src="Jellyfin.Plugin.JellyWrapped/jellywrapped.png" alt="Jellyfin Wrapped" width="720">

# Jellyfin Wrapped

**Your year on Jellyfin, Spotify Wrapped-style, as a Jellyfin plugin.**

![Jellyfin 12.2+](https://img.shields.io/badge/Jellyfin-12.2%2B-AA5CC3?logo=jellyfin&logoColor=white)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white)
![License: MIT](https://img.shields.io/badge/license-MIT-green)

</div>

Jellyfin Wrapped is a fork of [JellyWrapped](https://github.com/Catsuri33/jellywrapped) by Louis Michault. It adds:

- **Playback Reporting as the data source.** The [Playback Reporting](https://github.com/jellyfin/jellyfin-plugin-playbackreporting) plugin's database is read directly (read-only), so the full history it already holds is used. No separate container, nothing recorded twice. The built-in tracker is still available as an option.
- **Music first, the rest opt-in.** By default the recap only covers music. Admins can switch on movies and series, and limit it to some libraries.
- **Most watched studio.** A "studio of the year" slide when movies or series are on, plus top studios for movies and top networks for series.
- **A Wrapped season.** The recap of a year is released on a configurable date (1 December by default) and announced until the end of the season (31 December by default). Before that, users see a countdown. It works every year with no change.
- **A popup on the home page** the first time each user opens Jellyfin during the season, in addition to the banner.
- **Past Wrapped.** Older recaps stay available from the year picker and the countdown screen (can be turned off).
- **Admin preview** of a recap before its release (cannot be shared publicly).
- More animation: slide transitions, confetti, shimmering numbers.

Everything else comes from JellyWrapped: full-screen story slides (top tracks, artists, albums, genres, listening habits, persona, server ranking…), saving slides as images, public share links, an admin page listing every user's recap, English and French.

## Installation

### From the plugin repository

1. In Jellyfin, go to Dashboard → Plugins → Repositories and add:

   ```
   https://raw.githubusercontent.com/Arkaizn/jellywrapped/main/manifest.json
   ```

2. Install **Jellyfin Wrapped** from the catalog, plus **Playback Reporting** if it isn't installed yet.
3. For the popup, the banner and the "My Wrapped" menu entry, also install [File Transformation](https://github.com/IAmParadox27/jellyfin-plugin-file-transformation) or [JavaScript Injector](https://github.com/n00bcodr/Jellyfin-JavaScript-Injector). Jellyfin Wrapped registers with either one automatically.
4. Restart the Jellyfin process or container. The dashboard's "Restart" button keeps the old version loaded.

A release has to be published first (see [Releasing](#releasing)).

### Manually

Build the plugin (see [Building](#building)), then copy `Jellyfin.Plugin.JellyWrapped.dll`, `meta.json` and `jellywrapped.png` into `<jellyfin-data>/plugins/JellyfinWrapped/` (`/config/plugins/JellyfinWrapped/` with the official Docker image) and restart Jellyfin.

> [!NOTE]
> Do not install the original JellyWrapped next to this plugin: both use the `/JellyWrapped/` address.

### If the popup, banner and menu entry don't show up

They are added to the Jellyfin web interface by another plugin. Jellyfin Wrapped registers itself automatically, at startup, with whichever of these is installed:

- [File Transformation](https://github.com/IAmParadox27/jellyfin-plugin-file-transformation)
- [JavaScript Injector](https://github.com/n00bcodr/Jellyfin-JavaScript-Injector)

So normally there is nothing to configure: install one of them, restart the Jellyfin process or container, and reload the web interface with Ctrl+Shift+R. The line at the top of the Jellyfin Wrapped settings page says which plugin was used, or that none was detected.

If nothing appears on the home page during the Wrapped season even though one of them is installed, add the script by hand in JavaScript Injector:

1. Open Dashboard → Plugins → JavaScript Injector.
2. Add a new script, name it for example "Jellyfin Wrapped", enable it and paste:

   ```js
   (function () {
       const s = document.createElement('script');
       s.src = '/JellyWrapped/App/inject.js';
       document.head.appendChild(s);
   })();
   ```

   If Jellyfin runs under a base URL (for example `/jellyfin`), put it in front: `/jellyfin/JellyWrapped/App/inject.js`.
3. Save and reload Jellyfin with Ctrl+Shift+R.

The script only runs once per page, so it does no harm if it ends up being loaded both automatically and by hand.

To check that the season is active, open `https://<your-server>/JellyWrapped/Banner`: it returns the year being announced, or `null` outside the season.

> [!NOTE]
> Behind a caching proxy such as Cloudflare, the plugin's `.js` files can stay cached for a few hours after a plugin update. Purge the cache if the popup or banner still behaves like the old version.

## Usage

| Who | Where |
| --- | --- |
| Users | The popup or banner on the home page, the "My Wrapped" menu entry, or `https://<your-server>/JellyWrapped/` |
| Admins | Dashboard → Plugins → **Users' Wrapped** |
| Settings | Dashboard → Plugins → Jellyfin Wrapped |

Native clients (Android TV, Swiftfin, Roku…) do not run the web interface, so they cannot show the popup, the banner or the menu entry. The recap itself opens in any browser.

## Configuration

| Setting | Default |
| --- | --- |
| Read plays from | Playback Reporting |
| Music / Movies / Series in the recap | On / Off / Off |
| Libraries | All |
| Minimum listening time for a track | 30 s |
| Minimum watching time for a video | 120 s |
| Wrapped season | 1 Dec → 31 Dec |
| Home banner / home popup | On / On |
| Past years' recaps | On |
| Admin preview before the season | On |
| Compare users across the server (anonymous ranking) | On |
| Allow public share links | On |
| Add the menu entry | On |

The season start date belongs to the recap's year (a season from 1 to 31 December 2026 releases the 2026 recap). A season starting in January to June is about the previous year: a season from 2 to 31 January 2027 releases the 2026 recap.

## Data & privacy

- With Playback Reporting as the source, its database (`<jellyfin-data>/data/playback_reporting.db`) is only read. Plays of items deleted from the library are kept, rebuilt from the name Playback Reporting stored.
- With the built-in tracker, plays are stored under `<jellyfin-data>/data/jellywrapped/history/<year>.jsonl`.
- Public share links are stored in `<jellyfin-data>/data/jellywrapped/shares.json`.

Nothing is sent to a third-party service.

## Building

Building requires the .NET 10 SDK. A `shell.nix` is provided:

```sh
nix-shell
dotnet build Jellyfin.Plugin.JellyWrapped.slnx -c Release
dotnet test Jellyfin.Plugin.JellyWrapped.slnx -c Release
```

The files to install end up in `Jellyfin.Plugin.JellyWrapped/bin/Release/net10.0/`.

> [!TIP]
> `/JellyWrapped/App/#s=3` opens the recap directly on the fourth slide, which is handy when working on the interface.

### Releasing

Push a version tag:

```sh
git tag v1.1.0.0
git push origin v1.1.0.0
```

The `Release Plugin` workflow then:

1. builds the plugin with that version;
2. publishes `jellywrapped_<version>.zip` as a GitHub release, with the commits since the previous tag as changelog;
3. adds the version to `manifest.json` on `main`, which is the plugin repository Jellyfin reads.

The Jellyfin version the release targets comes from `targetAbi` in `Jellyfin.Plugin.JellyWrapped/meta.json`.

### Adding a language

All the texts live in `Jellyfin.Plugin.JellyWrapped/Web/lang-<code>.json`, where `<code>` is a two-letter language code.

1. Copy `lang-en.json` to `lang-<code>.json`.
2. Set `_locale` to the matching locale (for example `de-DE`). It is used to format dates and numbers.
3. Translate the values. Entries written as `{ "one": …, "other": … }` are plural forms; `{n}`, `{name}` and the other placeholders are filled in by the code.
4. Build: every `lang-*.json` file is embedded automatically.

<details>
<summary><b>Project layout</b></summary>

| Folder | Role |
| --- | --- |
| `Tracking/` | Listens to playback events and measures the time played |
| `Data/` | Play history store |
| `Stats/` | Builds the yearly recap |
| `Sharing/` | Public share links |
| `Api/` | REST API and web app hosting |
| `Web/` | Story web app, translations and the script injected into Jellyfin |
| `Configuration/` | Settings and admin dashboard pages |

</details>

<details>
<summary><b>API</b></summary>

| Method | Route | Access |
| --- | --- | --- |
| `GET` | `/JellyWrapped/Years?tz=` | User |
| `GET` | `/JellyWrapped/Report/{year}?tz=` | User |
| `POST` `DELETE` | `/JellyWrapped/Shares/{year}` | User |
| `GET` | `/JellyWrapped/Shared/{token}` | Public |
| `GET` | `/JellyWrapped/Banner` | Public |
| `GET` | `/JellyWrapped/Admin/Users?year=&tz=` | Admin |
| `GET` | `/JellyWrapped/Admin/Report/{userId}/{year}?tz=` | Admin |
| `GET` | `/JellyWrapped/Status` | Admin |
| `POST` | `/JellyWrapped/Import/PlaybackReporting` | Admin |

`tz` is an IANA time zone (for example `Europe/Paris`), used to assign plays to the right day and hour.

</details>

## License

The source code is released under the [MIT License](LICENSE). Based on the [Jellyfin plugin template](https://github.com/jellyfin/jellyfin-plugin-template).

Jellyfin itself is licensed under GPL-2.0, so a compiled build of the plugin, linked against Jellyfin's libraries, is distributed under GPL terms.
