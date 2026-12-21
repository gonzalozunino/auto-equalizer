# Microsoft Store listing

Text to paste into Partner Center. Store listing language: English (United States).

## Product name
AutoEqualizer

## Description (first line is required by Store policy 10.2.4)

Requires Equalizer APO, a free, open-source system equalizer that you install separately. AutoEqualizer shows you how on first run.

AutoEqualizer listens to what you're playing and reshapes your sound to fit it. Put on the Rolling Stones and the guitars and drums get room to breathe. Switch to Metallica and the low end tightens and the highs bite. Jump to Miles Davis, Bad Bunny or Debussy and the curve glides to match, song after song, without you touching a slider.

It works system-wide, with Spotify or any player that shows up in Windows' media controls, and needs no account, key or login.

• Per-song genre detection: each song is matched to Rock, Metal, Pop, Hip-hop, Electronic, Jazz, Classical, Acoustic, Latin or R&B / Soul.
• A Default preset for everything else, which you can tune yourself.
• Your own presets: shape 10 bands while you listen, name them, edit or delete them any time.
• Overlay mode: a small, translucent, always-on-top panel with the live EQ, which can be click-through over games and videos.
• Private by design: no accounts, ads or telemetry. The only thing sent is the playing song's title and artist, to Apple's iTunes Search API, and you can turn that off in Settings.
• Free and open source (MIT): https://github.com/gonzalozunino/auto-equalizer

AutoEqualizer is not affiliated with Spotify, Apple or Equalizer APO.

## Short description
Tunes your equalizer to the genre of every song, automatically.

## What's new in this version
First release on the Microsoft Store.

## Product features (up to 20, 200 characters each)
- Switches the EQ preset to match each song's genre, automatically
- Ten genre presets plus a Default you can tune
- Create, edit and delete your own 10-band presets
- Overlay mode: a small always-on-top live EQ panel
- Works with Spotify and any player in Windows media controls
- No account, ads or telemetry; online genre lookup can be turned off

## Search terms (up to 7)
equalizer, EQ, Spotify, genre, audio, Equalizer APO, music

## Category
Music (subcategory: none). Alternative: Utilities & tools.

## Privacy policy URL
https://github.com/gonzalozunino/auto-equalizer/blob/main/PRIVACY.md

## Website / support contact
https://github.com/gonzalozunino/auto-equalizer
https://github.com/gonzalozunino/auto-equalizer/issues

## Copyright and trademark info
© 2026 gonzalozunino and AutoEqualizer contributors. MIT License.

## Additional license terms
MIT License: https://github.com/gonzalozunino/auto-equalizer/blob/main/LICENSE

## System requirements (notes)
Windows 10 version 2004 or later, 64-bit. Requires Equalizer APO (free) and a restart after installing it.

## Age rating questionnaire (IARC)
Category: "All other app types". Answer No to violence, sexual content, gambling, controlled substances, user-generated content sharing, location sharing, purchases. The app does connect to the internet (iTunes Search API) but has no user interaction or chat.

## Pricing and availability
Free. All markets. Discoverable in the Store.

## Notes for certification (Submission options > Notes for certification)

AutoEqualizer is a free, open-source (MIT) system-wide auto-equalizer: https://github.com/gonzalozunino/auto-equalizer

Dependency (policy 10.2.4): it controls Equalizer APO (https://sourceforge.net/projects/equalizerapo/), a free GPL-2.0 Audio Processing Object for the Windows audio engine. It is not a kernel driver or NT service. The package does not include or install it; on first run the app shows a setup screen that links to APO's official download page. The dependency is disclosed in the first line of the description.

How it works: the app reads the playing song from Windows' media session (GlobalSystemMediaTransportControlsSessionManager), looks up the genre with Apple's iTunes Search API (title and artist only; can be turned off in Settings), and writes a 10-band preset to Equalizer APO's config folder (C:\Program Files\EqualizerAPO\config). After the user clicks "Allow access", it runs icacls.exe once with a UAC prompt to let the Users group edit that folder, the same permission APO's own Configuration Editor needs. Before changing APO's config.txt it saves a backup as config.before-autoequalizer.txt.

To test without Equalizer APO: the app opens to the setup screen; "Set up later" opens the main window, which shows the song and genre but can't change the sound. To test fully: install Equalizer APO, select the output device, restart, open AutoEqualizer, click "Allow access", then play a song in Spotify or any player.

The startup task launches the app minimized to the tray at sign-in; users can turn it off in Settings > Apps > Startup.

## Screenshots needed (1366x768 or larger, PNG)
1. Main window playing a song, Auto on, genre preset selected.
2. Your presets with the preset editor open.
3. Overlay mode over a desktop.
4. Settings panel.
