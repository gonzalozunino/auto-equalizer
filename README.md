# AutoEqualizer

**Your music, tuned to every song, automatically.**

AutoEqualizer listens to what you're playing and reshapes your sound to fit it. Put on the Rolling Stones and
the guitars and drums get room to breathe. Switch to Metallica and the low end tightens and the highs bite.
Jump to Miles Davis, Bad Bunny or Debussy and the curve glides to match, song after song, without you touching
a slider.

It works system-wide on Windows, with Spotify or any player that shows up in Windows' media controls, and it
needs no accounts, keys or logins: install it, press play, and it does the rest.

## Highlights

- **Per-song genre detection.** Each track is looked up in Apple's free iTunes catalog and mapped to one of
  ten presets: Rock, Metal, Pop, Hip-hop, Electronic, Jazz, Classical, Acoustic, Latin and R&B. If the song
  isn't listed it uses the artist's usual genre; if nothing is found it uses your Default preset (flat until you edit it) and Auto stays on.
- **Smooth, system-wide EQ.** A 10-band curve is applied to everything you hear through
  [Equalizer APO](https://sourceforge.net/projects/equalizerapo/), with automatic headroom so boosted bands
  never clip. Spotify's own equalizer can't be controlled by other apps; this one can.
- **Overlay mode.** A small, translucent, always-on-top panel shows only the animated EQ and the current
  genre. Drag it anywhere, set its opacity, or make it click-through so it can sit over a game or a video.
- **Designed for Windows 11.** Fluent look with a dark theme and Mica background, built with WPF and
  [WPF-UI](https://github.com/lepoco/wpfui). Lives quietly in the system tray.
- **Your call, any time.** Pick a preset by hand and it stays until you switch Auto back on.
- **Private by design.** No accounts or telemetry. The only thing sent is the playing song's title and
  artist, to Apple's iTunes Search API, and you can turn that off. See the [privacy policy](PRIVACY.md).
- **Free and open source** under the MIT license.

## Download

Get **`AutoEqualizer-Setup.exe`** from the
[latest release](https://github.com/gonzalozunino/auto-equalizer/releases/latest).
It installs the app and, if you don't have it yet, Equalizer APO too: tick your speakers or headphones
when asked and restart once. For Windows 10 (2004 or newer) and Windows 11, 64-bit.

Already have Equalizer APO? `AutoEqualizer.exe` on the same page is a portable single file, no install
needed. Until releases are signed, Windows SmartScreen may warn that the app is unrecognised; choose
**More info → Run anyway**. See the [code signing policy](CODE_SIGNING.md).

Builds of every commit are also available under
[Actions → Build](https://github.com/gonzalozunino/auto-equalizer/actions/workflows/build.yml).

## How it works

1. Windows tells AutoEqualizer which song is playing (the same info as the volume flyout), preferring Spotify.
2. The song's genre is looked up in the iTunes catalog and cached, so repeat plays are instant.
3. The matching preset is written to Equalizer APO, which applies it within a moment.

On first run AutoEqualizer takes over Equalizer APO's `config.txt`; your previous one is saved as
`config.before-autoequalizer.txt`. If Windows blocks the write, the app shows an **Allow access** button.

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

## Code signing policy

Free code signing provided by [SignPath.io](https://about.signpath.io/), certificate by
[SignPath Foundation](https://signpath.org/). Who builds, reviews and approves signed releases is listed in the
[Code signing policy](CODE_SIGNING.md); what the app sends over the network is in the [Privacy policy](PRIVACY.md).

## License

[MIT](LICENSE). Free to use, modify and share.

Built with [WPF-UI](https://github.com/lepoco/wpfui) (MIT) and
[Hardcodet NotifyIcon](https://github.com/hardcodet/wpf-notifyicon) (MIT). Genre data from the
[iTunes Search API](https://performance-partners.apple.com/search-api). Uses [Equalizer APO](https://sourceforge.net/projects/equalizerapo/) (GPL-2.0), a separate program whose
unmodified installer is included in AutoEqualizer-Setup (see THIRD-PARTY-NOTICES.txt). AutoEqualizer is not affiliated with Spotify.
