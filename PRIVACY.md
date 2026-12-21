# Privacy policy

_Last updated: December 21, 2026_

AutoEqualizer has no accounts, no analytics, no ads and no telemetry. It does not run any server of its own.
This page explains the one thing it sends over the internet, and how to turn it off.

## What is sent, and to whom

To pick a preset, AutoEqualizer needs the genre of the song you are playing. When a new song starts, it asks
Apple's public **iTunes Search API** (`itunes.apple.com`) for it. That request contains:

- the song's **title** and **artist**, as Windows shows them in its media controls.

Like any web request, it also reaches Apple with your IP address and the app's name and version
(`AutoEqualizer/x.y`) as the user agent. Nothing else is sent: no account, device ID, listening history or
file from your computer. Apple handles these requests under its own
[privacy policy](https://www.apple.com/legal/privacy/).

## What is kept on your computer

Everything AutoEqualizer stores stays in `%AppData%\AutoEqualizer` on your PC and is never uploaded:

- `genre-cache.json`: songs already looked up and the genre found, so the same song isn't asked twice.
- `presets.json`: your own presets, including Default.
- `settings.json`: your preferences.

Uninstalling removes the app; delete that folder to remove these files too.

## Turning it off

The lookup is optional:

- **During installation**, untick **Look up song genres online (Apple iTunes)**.
- **In the app**, open **Settings** (gear button in the title bar) and turn off **Look up genres online**.

With it off, AutoEqualizer sends nothing at all. Auto then uses your **Default** preset for every song, and
you can still pick any preset by hand.

## Other network activity

AutoEqualizer only opens a web page when you click a link in it, such as **Download** for Equalizer APO,
and then it is your browser that opens the page. The installer contains everything it needs and downloads
nothing.

## Changes and contact

Changes to this policy are made in this file, so its history is public in the repository. Questions or
concerns: open an issue at https://github.com/gonzalozunino/auto-equalizer/issues.
