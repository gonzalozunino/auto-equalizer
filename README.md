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
