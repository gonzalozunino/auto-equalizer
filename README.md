# AutoEqualizer

A Windows 11 app that switches your equalizer to match the genre of the song playing in Spotify.
Rolling Stones gets the Rock preset, Metallica gets Metal, and so on.

- Fluent design (dark theme, Mica background) built with WPF and [WPF-UI](https://github.com/lepoco/wpfui).
- **Overlay mode:** a small always-on-top panel that shows only the animated EQ and current genre.
  Drag it anywhere, change its opacity, or make it click-through so it can sit over games and videos.
- Lives in the system tray. Closing the window keeps it running.
- The EQ itself is applied system-wide through [Equalizer APO](https://sourceforge.net/projects/equalizerapo/)
  (Spotify's built-in equalizer can't be controlled by other apps).

## Download

Get **`AutoEqualizer-Setup.exe`** from the [latest release](../../releases/latest). It installs the app and,
if you don't have it yet, Equalizer APO too: tick your speakers or headphones when asked, and restart once.
For Windows 10 (2004 or newer) and Windows 11, 64-bit.

Already have Equalizer APO? `AutoEqualizer.exe` on the same page is a portable single file, no install needed.
Windows SmartScreen may warn that the app is unrecognised because it isn't code-signed; choose
**More info → Run anyway**.

Builds of every commit are also available under **Actions → Build** (artifact `AutoEqualizer-win-x64`).

## First-time setup

1. **Equalizer APO.** The setup installs it for you (portable exe: install it yourself), tick the speakers or
   headphones you listen on, and restart Windows. AutoEqualizer then takes over its config (your old `config.txt` is backed up as
   `config.before-autoequalizer.txt`). If Windows blocks the write, the app shows an "Allow access" button.
2. **Spotify (for genres).** In the [Spotify developer dashboard](https://developer.spotify.com/dashboard), create an app,
   tick **Web API**, and add the redirect URI `http://127.0.0.1:43821/callback`. Paste the app's Client ID into
   AutoEqualizer and press **Connect**. Each person uses their own Client ID (Spotify limits a development-mode
   app to five users and requires its owner to have Premium). Without Spotify, genres come from MusicBrainz only.

Genres for each song come from **Last.fm** song tags (built into release builds), Spotify's artist genres and
MusicBrainz, combined so that the song's own tags count most. Building from source? Put a free
[Last.fm API key](https://www.last.fm/api/account/create) in the `LASTFM_API_KEY` environment variable
(or `LastFmApiKey` in `%AppData%\AutoEqualizer\settings.json`).

The current song is read from Windows' media controls, so detection itself needs no login.

## Build locally

Requires the .NET 10 SDK.

```
dotnet test tests/AutoEqualizer.Core.Tests
dotnet run --project src/AutoEqualizer
```

## Layout

- `src/AutoEqualizer.Core`: platform-independent logic (genres, presets, genre mapping, Equalizer APO config).
- `src/AutoEqualizer`: the WPF app (windows, overlay, tray, Windows integrations).
- `tests/AutoEqualizer.Core.Tests`: unit tests for the core library.

## Releasing

Push a tag such as `v0.2.0`; the Release workflow builds the exe and publishes a GitHub Release.
Tags starting with `v0.` or containing `-` are marked as pre-releases.

## License

[MIT](LICENSE). Free to use, modify and share.

Built with [WPF-UI](https://github.com/lepoco/wpfui) (MIT) and
[Hardcodet NotifyIcon](https://github.com/hardcodet/wpf-notifyicon) (MIT). Genre data from the
[Spotify Web API](https://developer.spotify.com/documentation/web-api) and [MusicBrainz](https://musicbrainz.org)
(CC0 / CC BY-NC-SA). Works with [Equalizer APO](https://sourceforge.net/projects/equalizerapo/) (GPL-2.0),
which is installed separately and not bundled. AutoEqualizer is not affiliated with Spotify.
