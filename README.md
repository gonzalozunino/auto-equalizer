# AutoEqualizer

**Your music, tuned to every song, automatically.**

AutoEqualizer listens to what you're playing and reshapes your sound to fit it. Put on the Rolling Stones and
the guitars and drums get room to breathe. Switch to Metallica and the low end tightens and the highs bite.
Jump to Miles Davis, Bad Bunny or Debussy and the curve changes to match, song after song, without you touching
a slider.

It works system-wide on Windows, with Spotify or any player that shows up in Windows' media controls, and it
needs no accounts, keys or logins: install it, press play, and it does the rest.

## Highlights

- **Per-song genre detection.** Each track is looked up in Apple's free iTunes catalog and mapped to one of
  ten presets: Rock, Metal, Pop, Hip-hop, Electronic, Jazz, Classical, Acoustic, Latin and R&B / Soul. If the
  song isn't listed, it uses the artist's usual genre.
- **A Default for everything else.** When no genre is found, AutoEqualizer plays your **Default** preset (flat
  until you change it), says so on screen, and keeps Auto on so the next song switches again.
- **System-wide EQ.** A 10-band curve is applied to everything you hear through
  [Equalizer APO](https://sourceforge.net/projects/equalizerapo/), with automatic headroom for boosted
  bands and the same loudness for every preset, so the volume doesn't jump when the genre changes.
  Spotify's own equalizer can't be controlled by other apps; this one can.
- **Fuller sound at low volume.** Optional: turn it on in **Settings** and bass and treble rise a little when
  Windows volume is low, when music usually sounds thin.
- **Your say on genres.** If a genre is wrong or missing, click the genre label next to the song and set the right
  one for that song or that artist. AutoEqualizer remembers it.
- **Your own presets.** Press **+ New preset** under **Your presets**, shape the 10 bands while you listen,
  and name it. Each card has a pencil to edit it and a bin to delete it.
- **See why it sounds that way.** Click a song's title or cover to see what shapes its sound, step by step: the
  preset, My Sound, the low-volume boost and your session.
- **See what's in each song.** Optional: AutoEqualizer listens to your music app, on your PC only, and shows how much bass,
  mids and treble the song has next to typical music, before the equalizer. If a song already has much more deep bass than
  others of its genre, it offers to ease the preset for that song. The audio is never recorded or sent.
- **Blind tests.** Not sure a change is better? Compare the two sounds without knowing which is which, at the same loudness. It
  repeats the same four seconds and stops when your preference is clear: 3 to 6 rounds for headphones, up to 10 songs for the
  presets. If you prefer the eased sound, you can let AutoEqualizer ease presets by itself, always telling you and with Undo.
- **Ask why a song sounds that way.** “Why does this sound boomy?” tells you what comes from the song and what from the preset, and
  offers a precise fix for that song only. See **Sound Assistant** below.
- **Headphone correction.** If your headphones are one of the more than 6,000 models that someone measured, AutoEqualizer offers to fix what
  they add or miss, under your presets and only on that output. You can also import your own filters.
- **A/B comparison.** One button switches between your EQ and the original sound at a similar volume.
- **Calls and podcasts.** Optional: pause the EQ during calls, and make speech clearer in podcasts and audiobooks.
- **Move the curve and hear it.** Drag any point of the curve in the main window, Lounge or the overlay. Your adjustment stays on with every
  song until you press **Reset**, and **Save** keeps it in the preset. A double click puts one band back.
- **Overlay mode.** One button in the title bar turns the whole app into a small, translucent,
  always-on-top panel with the live EQ and the current genre. Drag it anywhere; set its opacity in Settings (50% by default) or right-click for opacity,
  click-through (so it can sit over a game or a video) and back to the full window.
- **Designed for Windows 11.** Fluent look with a dark theme and Mica background, built with WPF and
  [WPF-UI](https://github.com/lepoco/wpfui). Lives quietly in the system tray.
- **Private by design.** No accounts, ads or telemetry. The only thing sent is the playing song's title and
  artist, to Apple's iTunes Search API, and you can switch that off in the installer or in **Settings**.
  See the [privacy policy](PRIVACY.md).
- **Free and open source** under the MIT license.

## Using it

- **Quick Start** shows you around the first time you open the app. Replay it, or see **What's new**, under
  **Settings → App & help**.
- **Auto by genre** (top right) follows the music. Its preset card is highlighted and marked **AUTO**.
- Click the **genre label** beside the song to change its genre, for this song or for the artist. Auto turns off
  until you switch it back on; from then on it uses the genre you saved. **Forget my choice**, in the same menu,
  removes it.
- Point at a genre card and click its pencil to change how that genre sounds. **Reset to original** brings the
  shipped sound back.
- Click any preset card, or one of your own, to pick it by hand. Auto turns off so your choice sticks;
  switch it back on to follow the music again.
- **Default** is always first under **Your presets**. You can change how it sounds with the pencil, but it
  can't be renamed or deleted.
- Click the song's **title or cover** to see each adjustment in use and what it changes in the graph. The last line,
  **What you hear**, compares the total with the original song. Looking doesn't change the sound.
- After a minute of a song, **What's in this song** can offer to ease the preset. Your answer is kept for the next time;
  turn that off or forget it all in **Settings → Playback → Song listening**.
- **Compare them blind** next to that offer opens the blind test, one round for each song. Close it any time: it continues where
  you left it, also from **Ease presets automatically** in Settings. The headphone correction has its own test, with any song or
  with the app's own sample if nothing plays. If your music app can't jump back, the song just goes on while you compare.
- **A/B** in the title bar plays the original sound at a similar volume. Click it again to go back to your EQ. It's also
  in the tray menu and in the overlay's right-click menu. To compare without matching the volume, turn on
  **Settings → Playback → Advanced playback → True 0 dB bypass**; the original may then sound louder.
- The **gear** in the title bar opens **Settings**, with a search box and three categories: **Playback**, **My Sound**
  and **App & help**. The online genre lookup and the privacy policy are under **Playback**; **Clear genre cache** is
  there too, under **Advanced playback**.
- These options are off until you turn them on in **Settings**:
  - **Pause EQ during calls** flattens the EQ when a supported app, such as Teams, Zoom, Discord, WhatsApp or a
    browser, is in a call, and brings it back shortly after you hang up. **Resume EQ** brings it back sooner. It reads which apps
    are using audio and never records it.
  - **Voice clarity for podcasts** uses a curve made for speech when Auto is on and a podcast or audiobook is
    recognized from the player, title or genre.
  - **Smooth EQ transitions** (experimental) ease into the new preset when songs or sessions change.
  - **Global A/B shortcut**: **Ctrl+Shift+F9** switches A/B from any app.
  - **Global voice shortcut**: **Ctrl+Shift+F10** lets you ask Sound Assistant for a change from any app. It listens
    for up to 8 seconds, or until you press it again, and starts a session if it understands you.
- **Default audio output** under **Settings → My Sound** shows which Windows playback device is selected and whether Equalizer APO
  is registered for it. The main screen shows a device setup warning only when the current player
  has an active Windows audio session on that output. For remote playback or an unrecognized player,
  you can still open **Settings**. If setup is needed, open **Device Selector** or **Sound settings** from
  the banner, make the change and click **Check again**. When Windows reports a switch, the low-volume boost
  waits for a volume reading from the new output before adding bass and treble. Detection reads
  Windows settings locally without recording sound. A player routed to a different output may use other effects.
- **Settings → My Sound → Headphone correction** finds your headphones by the name of the output, or by the model you search for.
  Compare **Before** and **After** at the same loudness, choose the amount and press **Use correction**. **Import file** reads a `.txt` with
  parametric filters from AutoEq, squig.link or Room EQ Wizard. The A/B button and calls play without the correction. If you had calibrated
  My Sound, it waits until you calibrate it with the correction on, so nothing is corrected twice.
- **Settings → My Sound → Calibrate** plays two versions of the same four seconds, of your song or of a built-in
  sample, and asks which one you like better, 6 to 12 times. Then compare **Original** and **My Sound**, with their names or in
  **Blind mode**, adjust the intensity and save it for this Windows output. Switching outputs
  cancels an unfinished test. Recalibrate whenever you like and discard to keep your previous profile.
- With a saved profile the main EQ compares the dashed **Preset** with the colored **Output** before
  preamp, including any low-volume boost. Hover a band for both values. The **My Sound** switch bypasses
  the correction without losing the intensity saved for this output. The **×** hides the comparison
  without changing playback. Restore it under **Settings → Show My Sound comparison**.
  **Remove profile** asks before deleting the calibration for the selected output.
- **Settings → Learn from saved presets** appears after calibration and starts off. Save your manual
  changes or Sound Assistant edits to teach My Sound. After three similar saves in one genre,
  choose **Only Rock** (for example) or **All genres**. Until you choose, the preference stays
  in that genre. Use **Undo** to reverse a decision or **Forget all** to clear learned preferences for this output.
- **Sound Assistant** in the title bar asks what you're listening for. Type it, or press the microphone and
  say it, in English: a moment (“dinner with friends”, “working”, “late at night”, “house party”), up to three
  changes (“more bassy cleaner vocals”) or both (“late at night, clearer vocals”). **Before** and **After** take turns on the
  same four seconds of your song, equally loud. Adjust the intensity, or turn on **Blind mode** to choose without knowing which is which.
- **Settings → Personalize Sound Assistant** starts off. After you use the same change three times in one genre, it starts at the
  strength you usually pick, and says so. It stays on this PC, each output has its own, and you can forget it whenever you like.
- **Ask about the song**: “why does this sound boomy?” or “why does this sound harsh?”. It compares the song with others of its genre, once
  you let the app listen to your music, and proposes a change. Compare it, say “a bit less bass” to adjust it, and press
  **Use for this song**. It comes back the next time that song plays, and other songs stay as they are. **Copy for Equalizer APO** gives you the exact filters.
- **Use for this session** keeps that change on top of every preset while Auto goes on changing the genre. It shows
  under the song and in the overlay. Click it to adjust it, or **×** to end it. It also ends when you close the app
  or after 30 minutes without music. Nothing is saved.
  **Edit as new preset** saves it as one of your presets instead.
- The microphone opens only when you press the button or the voice shortcut, and the music is turned down meanwhile. Your voice is read on your PC by a
  bundled speech model and never saved or sent.
- For unfamiliar phrasing like “the singer is barely audible”,
  a bundled English model looks for the closest sound category. Direction checks select an existing curve.
  “Cleaner” reduces muddy low mids. Try “slightly more bass”, “more bassy” or “extreme bass”
  for three strengths. The strongest setting boosts a wider range of low frequencies while
  keeping the suggested change within ±2 dB per band. Requests stay on your PC and do not train the model.
  See [listener language and examples](docs/listener-language.md).

## Download

**From GitHub:** get **`AutoEqualizer-Setup.exe`** from the
[Releases page](https://github.com/gonzalozunino/auto-equalizer/releases).
It installs the app and, if you don't have it yet, Equalizer APO too: tick your speakers or headphones
when asked and restart once. For Windows 10 (2004 or newer) and Windows 11, 64-bit.

**From the Microsoft Store:** get
[AutoEqualizer](https://apps.microsoft.com/detail/9NMLTRLR9CQ0), signed by Microsoft and updated by the Store. This version doesn't include
Equalizer APO: a setup screen shows you how to install it the first time. New versions can arrive a little later
than on GitHub, once Microsoft certifies them.

Already have Equalizer APO? `AutoEqualizer.exe` on the Releases page is a portable single file, no install
needed. The GitHub downloads aren't code-signed, so Windows SmartScreen may warn that the app is
unrecognised; choose **More info → Run anyway**.

Builds of every commit are also available under
[Actions → Build](https://github.com/gonzalozunino/auto-equalizer/actions/workflows/build.yml).

## How it works

1. Windows tells AutoEqualizer which song is playing (the same info as the volume flyout), preferring Spotify.
2. The song's genre is looked up in the iTunes catalog and cached on your PC, so repeat plays are instant.
   No genre, or lookup turned off: the Default preset.
3. The matching preset is written to Equalizer APO, which applies it within a moment.

On first run AutoEqualizer takes over Equalizer APO's `config.txt`; your previous one is saved as
`config.before-autoequalizer.txt`. If Windows blocks the write, the app shows an **Allow access** button.

## Build locally

Requires the .NET 10 SDK. The first build downloads the pinned bge-micro-v2 ONNX model and
vocabulary, and the Whisper tiny.en speech model (41 MB), from Hugging Face into `src/AutoEqualizer.Core/obj/`.
MSBuild verifies every SHA-256 hash before embedding the files. The installed assistant works offline.

```
dotnet test tests/AutoEqualizer.Core.Tests
dotnet run --project src/AutoEqualizer
```

## Layout

- `src/AutoEqualizer.Core`: platform-independent logic (genres, presets, genre mapping, Equalizer APO config).
- `src/AutoEqualizer`: the WPF app (windows, overlay, tray, Windows integrations).
- `tests/AutoEqualizer.Core.Tests`: unit tests for the core library.
- `tests/AutoEqualizer.SoundDna.Tests`: tests for the app's windows and controller. They need Windows.
- `store/release.py`: version, notes and Microsoft Store submission, with tests in `store/tests`.
- `tools/StoreScreenshots`: takes the Store screenshots.
- `tools/make_headphones.py`: makes the list of headphone corrections from [OPRA](https://github.com/opra-project/OPRA) (CC BY-SA 4.0).
- `tools/ListenerTraining`: trains and evaluates the bundled model that interprets Sound Assistant requests.

## Releasing

```
./release.sh patch              # fixes: 0.3.0 -> 0.3.1
./release.sh minor              # new features: 0.3.0 -> 0.4.0
./release.sh minor --dry-run    # try it without publishing anything
./release.sh minor --tour       # include the new in-app tour without prompting
./release.sh patch --no-tour    # keep the existing tours without prompting
```

It runs in Git Bash and needs [GitHub CLI](https://cli.github.com). Or open
[Actions → Release](https://github.com/gonzalozunino/auto-equalizer/actions/workflows/release.yml) and press
**Run workflow**. It works out the version, runs the tests, builds the installer, the portable exe and the Store package,
takes the Store screenshots from the real windows, publishes the GitHub release and sends the update to the Microsoft
Store, where it goes live by itself once certified. If a step fails before the Store accepts the update, nothing is
published.

- **In-app tours**. Answer “Include a new in-app What's New tour in this release?” in the terminal or choose
  **yes** or **no** in Actions. For **yes**, append a group with the exact next version and its steps to
  [WhatsNew.json](src/AutoEqualizer/WhatsNew.json) and merge it into main before releasing. Copy a step and
  set its target to Song, Genre, Menu, Presets, Assistant, Session, Profile, Learning or Why. For **no**, leave
  the catalog unchanged. A mismatch stops the build, including dry runs. Existing users can still replay
  the last tour and see pending updates. Quick Start and Store notes are independent of this choice.
- **Notes:** taken from the "What's new" section of the pull requests merged since the last release, if they change
  something in `src`. The section is optional. A change without it is announced with its commit's title. If nothing
  users would notice has changed, the release stops.
- **Screenshots:** the scenes are in `tools/StoreScreenshots`, their order and captions in `store/screenshots.json`.
- **Store credential:** the repository secrets `STORE_TENANT_ID`, `STORE_CLIENT_ID` and `STORE_CLIENT_SECRET`, from a
  Microsoft Entra application with the Developer role in Partner Center. Without them the GitHub release still goes out,
  and the package, screenshots and notes are left in the run's artifact.
- **If something fails:** run it again. If the Store already took the update and only GitHub was missing, that run
  publishes the GitHub release and nothing is sent twice. A draft that was already in Partner Center is never touched:
  the release stops and says so. It also stops, keeping the hidden GitHub release, if Microsoft rejects or cancels the
  update later, or if there's no way to ask the Store: the error says what to do before running it again.
- Don't edit in Partner Center an update this created: Microsoft then blocks it from being sent by the workflow.

## License

[MIT](LICENSE). Free to use, modify and share.

Built with [WPF-UI](https://github.com/lepoco/wpfui) (MIT) and
[Hardcodet NotifyIcon](https://github.com/hardcodet/wpf-notifyicon) (MIT). Genre data from the
[iTunes Search API](https://performance-partners.apple.com/search-api). Uses [Equalizer APO](https://sourceforge.net/projects/equalizerapo/) (GPL-2.0), a separate program whose
unmodified installer is included in AutoEqualizer-Setup (see THIRD-PARTY-NOTICES.txt). AutoEqualizer is not affiliated with Spotify or Apple.
