# Privacy policy

_Last updated: December 29, 2026_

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

The song's cover comes from the player through Windows. It is only shown on screen: it isn't downloaded, saved or
sent anywhere.

When a default output needs setup and Windows reports playback, AutoEqualizer compares the player
name with active audio session process names on that output to decide whether to show a warning.
While you compare two sounds, it also checks this way that the music plays on this PC and not on another device.
These checks stay on the PC, record no audio and save no process names.

## Sound Assistant and the microphone

Sound Assistant requests are interpreted on this computer. The app does not log or send your text. The words of a
session are shown until it ends and are never saved to disk.

The microphone is optional. In Sound Assistant, pressing the microphone button starts a recording for up to
12 seconds. Recording stops earlier when you finish speaking, press stop or close the window.

The global voice shortcut is off by default. If you turn it on in Settings, pressing Ctrl+Shift+F10 in any
app starts voice input for up to 8 seconds. Finish speaking or press the shortcut again to stop. Turning
the shortcut off cancels the request. A recognized request can start a listening session automatically.

Both options use a speech model included in the app. Audio stays in memory on this computer and is discarded
after processing. The app never saves or sends the recording. You can block it in **Windows Settings → Privacy & security → Microphone** and type instead.

Questions about the playing song are answered from what was measured in it, on this computer. They need **Listen to your music**,
and Sound Assistant asks before turning it on. **Copy for Equalizer APO** puts the song's title and the equalizer settings on the
clipboard, only when you press it.

Saving a suggested preset stores its name and equalizer settings.

## Headphones

The list of headphone corrections comes with the app. AutoEqualizer compares it, on this computer, with the name Windows gives
your output, and what you type in the search isn't sent. The correction you use, its filters and amount, are saved on this computer for
that output, and so is **Not now**. Nothing is sent. The link to OPRA opens a web page only when you press it.

## Listening to your music

This is off by default. If you turn on **Listen to your music**, AutoEqualizer measures what the music app is playing, to
show how much bass, mids and treble each song has and compare it with others of its genre. Windows gives it the sound of that app and nothing else. If the player
is a web browser, that includes its other tabs. The microphone isn't used.

It pauses during calls, even if **Pause EQ during calls** is off. To notice them it checks every two seconds which apps are
using a microphone or playing sound, as that option does, without listening to them. The start of a call in the browser
that plays the music can be measured until that check. A call that you only listen to, without a microphone, isn't detected.

Each piece of sound is added to a few totals and dropped at once. The audio is never saved or sent. How loud each of the ten
equalizer bands was in the last four seconds is also kept in memory, as numbers, to match the volume of both sides of a comparison.

While **Remember songs on this PC** is on, AutoEqualizer keeps the songs it heard for a minute or more: title, artist, album,
those totals, the genre, whether you eased the preset and what you changed for that song with Sound Assistant. It keeps up to 2,000 and never sends them. Next time the song
plays, it starts from there. **Forget all** in the same place deletes them, with the changes you accepted. If you turned on
listening before this option existed, it starts off. With the option off, nothing new is saved and what was saved isn't used.

The blind test keeps your answers and, only while **Remember songs on this PC** is on, the title and artist of the songs you
compared, so that a song doesn't count twice. **Forget all** removes those names and leaves the answers.

Turn any of this off in **Settings → Playback → Song listening**.

## What is kept on your computer

Everything AutoEqualizer stores stays in `%AppData%\AutoEqualizer` on your PC and is never uploaded:

- `blind-tests.json`: your answers in the blind tests, with the songs' names only if you remember songs.
- `genre-cache.json`: songs already looked up and the genre found, so the same song isn't asked twice.
- `genre-choices.json`: the genres you set by hand for a song or an artist. Those songs aren't looked up online.
- `genre-presets.json`: your changes to the sound of a genre.
- `presets.json`: your own presets, including Default.
- `song-memory.json`: what was measured in each song, your choice and the changes made only for it, if you listen to songs and remember them.
- `settings.json`: your preferences.
- `sound-profiles/`: saved My Sound corrections, intensity and on/off state, one file per Windows playback endpoint
  identified by its local GUID. Calibration does not record audio or store individual votes.
- `headphones/`: the correction you use on each output, its filters and amount, or that you pressed **Not now**. One file per playback endpoint.
- `learned-preferences/`: up to 12 recent band changes per genre, scope choices and dismissals
  per playback endpoint. This excludes preset names, song titles and assistant text. Turning learning
  off, recalibrating or removing a calibration keeps this data. With a profile active, use
  **Settings → Learn from saved presets → Forget all** to clear learned preferences for that output.
- `usual-strengths.json`: if you turn on **Personalize Sound Assistant**, the change, the genre and the strength of your last
  choices per playback endpoint, up to 12 for each change and genre. This excludes your words and song titles. Turning it off
  keeps this data. **Settings → Personalize Sound Assistant → Forget all** clears it for the output in use.

Uninstalling removes the app; delete that folder to remove these files too. The Microsoft Store version keeps the
same files in its own app data folder, which Windows deletes when you uninstall it.

## Turning it off

The lookup is optional:

- **During installation** from GitHub, untick **Look up song genres online (Apple iTunes)**.
- **In the app**, open **Settings** (gear button in the title bar) and turn off **Look up genres online**.

With it off, AutoEqualizer sends nothing at all. Auto then uses your **Default** preset for every song, and
you can still pick any preset by hand.

## Other network activity

AutoEqualizer only opens a web page when you click a link in it, such as **Download** for Equalizer APO,
and then it is your browser that opens the page. The installer contains everything it needs and downloads
nothing. The Microsoft Store version doesn't include Equalizer APO; its setup screen links to APO's official
download page, which opens in your browser.

## Changes and contact

Changes to this policy are made in this file, so its history is public in the repository. Questions or
concerns: open an issue at https://github.com/gonzalozunino/auto-equalizer/issues.
