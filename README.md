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

Every push builds `AutoEqualizer.exe` in GitHub Actions. Open the latest run under **Actions → Build**
and download the `AutoEqualizer-win-x64` artifact. No install needed; it's a single self-contained file.

## First-time setup

1. **Equalizer APO.** Install it, tick the speakers or headphones you listen on, and restart Windows.
   AutoEqualizer then takes over its config (your old `config.txt` is backed up as
   `config.before-autoequalizer.txt`). If Windows blocks the write, the app shows an "Allow access" button.
2. **Spotify (for genres).** In the [Spotify developer dashboard](https://developer.spotify.com/dashboard), create an app,
   tick **Web API**, and add the redirect URI `http://127.0.0.1:43821/callback`. Paste the app's Client ID into
   AutoEqualizer and press **Connect**. Spotify's development mode requires the app owner to have Premium.
   Without Spotify, genres come from MusicBrainz only.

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
