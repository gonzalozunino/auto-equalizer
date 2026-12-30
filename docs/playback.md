# Local listening features

## Signal path

1. Select the genre, a custom preset or the current editor draft.
2. Apply the enabled [My Sound](personalization.md) offsets for the registered default endpoint at
   its saved intensity. Disabling a profile keeps the calibration. Hiding the comparison only affects the UI.
3. Apply the low-volume compensation if enabled.
4. Add the Sound Assistant session, if there is one. Editing a preset leaves it out.
5. Add the filters that Sound Assistant made for the playing song, if any. They are parametric, between the ten bands.
   Editing a preset leaves them out.
6. Apply any temporary Adaptive EQ cuts. Recompute the safe preamp and cap it at the level before those cuts.
7. Write the ten bands, the filters and the preamp to Equalizer APO at 0.1 dB resolution. Skip an identical rendered file.

A detected call replaces this whole path with a flat preset, and so does A/B. A call comes first. With voice clarity on,
the speech curve takes the place of the preset in step 1.

Equalizer APO uses a shared configuration. The profile follows the Windows default multimedia output.
Apps routed to other endpoints may have different audio paths. Registration and file access do not prove
that every player passes through the filters.

## Sound assistant

The assistant compares normalized words against a local index of English examples.
It accepts up to three compatible tone changes. Each clause needs a complete example and sufficient
word overlap. It rejects unknown or conflicting clauses instead of applying a partial change.
It is designed for short requests, not unrestricted conversation. Examples include “more bass and
clearer vocals”, “warmer”, “less muddy” and “reduce treble”.

A moment picks from the same changes:

| Moment | Changes |
| --- | --- |
| Dinner with friends | Softer vocals, softer highs |
| Working | Less bass, softer vocals |
| Late at night | Less bass, softer highs |
| House party | More bass, more treble |

These pairs are design choices, not measured preferences. Each one is a list of English expressions
(`Moments.cs`). A change named in the same request is added, and wins over an opposite one from the moment.
If any part about the sound isn't understood, the whole request is refused.

Combined suggestions are limited to ±2 dB per band, scaled by intensity, then clamped to ±12 dB.
The assistant graph and Before use the current output including My Sound and low-volume boost,
without any existing session. They follow the song, its preset and what was changed for it. The filters made for a song
play on both sides, but this graph only draws the ten bands. After applies the suggestion last, just as live sessions do.
The louder preview receives extra attenuation according to the app's loudness
estimate. A saved preset stores only the new base gains. No personal offsets are baked into the preset.

## Session

A session is a suggestion with its intensity, added to whatever preset plays. Auto stays on. It is kept in memory
only and ends by hand, when the app closes or after 30 minutes without music. Closing the app writes the plain preset
to Equalizer APO again. Saving a suggestion as a preset ends the session, so it isn't added twice.

## Why it sounds this way

Clicking the song lists what shapes its sound: the preset, My Sound, the low-volume compensation and the session, in the
order of the signal path. Layers that aren't in use don't show. `OutputProfiles.Stack` works them out, and
Equalizer APO gets the last layer's gains, so the list can't disagree with what plays.

The graph shows one line at a time, dashed before it and solid after it. The last line, "What you hear", compares with the
original song (0 dB). The words come from the average change in three groups of bands: 31 to 125 Hz, 1 and 2 kHz, and 8 and 16 kHz. Under
0.4 dB nothing is said, and under 1.25 dB it's "a little". A session uses the assistant's own description.

On opening, a line is added every 0.5 seconds and the curve grows with it. With Windows animations off, everything shows at once.
The view only explains. It doesn't change the sound, and the preamp isn't part of it.

## What's in this song

The line under the artist opens what the song itself sounds like, before AutoEqualizer changes anything. It is off until the
user turns it on (`Settings.ListenToSongs`). Only an offer that the user accepts changes the sound, as told below.

- **Capture.** `MusicCapture` uses Windows' process loopback (Windows 10 2004 and later) on the music app and its child
  processes. It comes before Equalizer APO, the output's own effects and the Windows volume, so every speaker gives the same
  reading. A player's own equalizer and volume are included. With a browser, every tab is.
- **Calls.** It stops at the first sign of a call, whether or not the EQ pauses for calls, and goes on four seconds after it
  ends. `CallDetector` runs every two seconds while either option is on. "Resume EQ" doesn't turn listening back on.
  The check goes on while the user speaks to the Sound Assistant; the EQ's own pause waits until they finish.
- **Measuring.** `SongListener` keeps totals, never audio: the average spectrum (8192-point windows at 48 kHz), the
  BS.1770 energy of each 100 ms and the highest peak. It skips the first two seconds of a song, ignores silences, needs 20
  seconds for a first answer and stops after ten minutes. A pause keeps what was heard. Another song, or the same
  title on another album, starts over.
- **Zones.** Sub, bass, low mids, mids, presence and brilliance, against typical music at the same level. Under 3 dB is
  "Typical" and from 6 dB it's "Much more" or "Much less". Both limits are design choices.
- **Typical music.** From 100 Hz to 4 kHz it falls 5 dB per octave, as measured on 772 hits (Pestana, Ma, Reiss, Barbosa
  and Black, "Spectral characteristics of popular commercial recordings 1950-2010", AES 135, 2013). The paper describes the ends without numbers, so
  those are estimates: the sub and the top of the brilliance zone are the least certain. The comparison with each genre is apart, below.
- **Peaks and contrast.** Peaks are given over the integrated loudness, and contrast is the loudness range of EBU Tech 3342,
  from the first minute on. Neither depends on the player's volume. Absolute loudness does, so it isn't shown.
- **Can't hear.** After eight seconds of silence while the player says that it's playing, or if Windows refuses the
  capture. If the sound stops later, the reading stays on screen with "Try again", which goes on from the
  totals so far. It also recovers by itself if the sound comes back.
- **Words.** They name zones, not instruments: the app can't tell a voice from a guitar.

### Easing the preset for a song

After a minute of a song, `GenreRange` compares each zone with the songs of its genre. If the song already has more of
something than most, and the preset adds more of it, the app offers to take part of that back.

- **Ranges.** Eight of every ten songs of the genre are inside. They come from 1,356 songs of the FMA dataset (Defferrard,
  Benzi, Vandergheynst and Bresson, 2017), measured with `SongListener`, at most 160 per genre and two per artist. The app has the
  ranges, not the songs. R&B (38 songs) and Latin (47) are the least certain, so they lean more on the rest.
- **Rule.** Half of what is over the range, up to 2 dB and up to what the preset adds. If no
  zone gets 1 dB it doesn't ask, and zones under 0.5 dB are left alone.
  It never raises anything and never touches what the preset lowers. The pre-amp stays where it was, so the rest
  doesn't get louder either. All the limits are design choices.
- **How often.** On artists that weren't used for the ranges, 17% of songs get an offer: from 9% in Classical to 24% in R&B.
- **When.** At 60 seconds, and again each time twice as much was heard, until the user answers. With 20 seconds, more songs
  got an offer that the whole song didn't justify: 10 of 78, against 3 at 60.
- **The answer** is for that song and genre, and `SongMemory` keeps it on the PC. The preset itself doesn't change.
  An unknown genre, a preset of your own, Flat and spoken content are never compared.
- **Not proven by ear.** The rule was checked against measurements, not with blind listening. That's why it asks first, and
  why each user can check it with the blind test below.

### Blind test

`BlindTest` checks whether the user prefers a change without knowing which sound has it.

- **A round.** Each round draws which letter has the change. Both must be heard before answering. "Can't tell" counts as not
  preferring the change. The score, and which sound stayed on for a song, are hidden until round 20.
- **Easing.** One round per song, on the songs that would get an offer. What the user picks stays for that song. If the song
  changes before the answer, the round is dropped.
- **Loudness.** Both sides play as loud as the quieter one, estimated from the bands measured in that song, so extra bass counts
  for more in a song with a lot of bass. Without a measurement it uses typical music. The match is calculated, not measured at the ear.
- **Result.** 15 of 20 passes. Guessing gets there about 1 time in 48 (binomial, p = 0.5). It tells what one person prefers
  on what they listened with, not which sound is better for everyone. Taking the test many times makes a lucky pass more likely.
- **Easing by itself.** Passing unlocks "Ease presets automatically", which stays off until the user turns it on. It uses the
  same rule and limits, says so in the song's view and can be undone for each song. An answer the user gave always wins. Failing a later
  test turns it off again.
- **Headphones.** The same 20 rounds with any song, for one model and amount. It unlocks nothing.

### Asking about a song

"Why does this sound boomy?" or "why does this sound harsh?" gets an answer from the same measurements. `SongQuestion`
recognizes the question, `SongReport` works out the answer and `AutoEqController.Ask` puts in what is playing.

- **Questions.** Boomy, muddy or harsh, in many wordings. Every word must be known: "make it sound boomy" and "why isn't
  this boomy?" ask for the opposite, so anything unfamiliar is left to the rest of the assistant.
- **The song.** Its zone against its genre's range, or against typical music (3 dB) when the genre has no range. It needs the
  same minute of music as easing. Boomy looks at bass and sub, muddy at low mids, harsh at presence and brilliance.
- **Where.** The listener also keeps the difference from typical music at 57 points, six per octave and a third of an octave
  wide, so the answer can say "strongest near 90 Hz".
- **The equalizer.** What the preset adds there, after easing, and My Sound, the low-volume boost and the session if they add to it.
- **The speaker.** The app can't hear it, and says so.
- **Filters.** A peak where the song has the most (Q 1.4) takes off half of what the song has over the range plus what the preset and
  the session add, from 1.5 to 4 dB. A second one beside it (Q 1) takes a third of that, unless the song is already thin
  there. What My Sound and the low-volume boost add isn't counted: it makes up for the speaker and the ear.
  They only lower, never by more than 6 dB, and the pre-amp doesn't rise. These numbers are design choices, not validated by ear.
- **A song that isn't the cause.** It says so and changes nothing. Less bass is still one click away, at 2 dB.
- **Follow-ups.** "A bit less bass" and "bring some bass back" move the change by steps, at most two each way. "A bit less" alone could
  mean either, so it asks. `SongQuestionTests` checks that no known way of asking goes in the opposite direction; the
  phrases were written by the developers, not collected from users.
- **Before and After** play at the same loudness: only the louder side is lowered.
- **Use for this song** keeps the filters in `SongMemory` for that song and that preset, so each preset can have its own. One change for the low end and one for
  the highs. Undo takes it back. Easing isn't offered on top. Between songs it stays until the next one's genre is known.
- **Copy for Equalizer APO** gives the whole sound as text, with the bands, the filters and the pre-amp.

## Calls

**Pause EQ during calls** is off by default. Every two seconds the app reads which processes have active Windows audio
sessions, on all inputs and outputs. It never reads the audio. `CallDetector` reports a call when a known call app, such as
Teams, Zoom, Discord or Slack, is using a microphone. Browsers and messaging apps must be capturing and playing at the
same time. AutoEqualizer itself and recording tools are ignored.

`CallStateTracker` waits four seconds before pausing and four before resuming. During the call the flat preset plays
at its usual -5 dB preamp. Calibration, A/B and the voice shortcut are unavailable. **Resume EQ** ignores the current call
until it ends, and turns A/B off. If A/B was on when the call started, it returns afterwards.

## Podcasts and audiobooks

**Voice clarity for podcasts** is off by default and only works in Auto. `SpokenContentDetector` looks at the player and
at explicit words in the title, artist or album before the genre lookup. After it, it looks at spoken genres and at titles
that look like episodes. A music genre rules out those later signals. A genre you chose for the song or artist wins.

The curve lowers 31 to 125 Hz and raises 1 to 4 kHz by up to 2.5 dB. Spoken content doesn't teach My Sound a genre.

## A/B

A/B plays a flat preset, attenuated to match the estimated loudness of the sound in use. **True 0 dB bypass** removes the
EQ and that attenuation. Starting a preset edit or a new session turns A/B off. If Equalizer APO's file can't be
written, A/B stays as it was and the status line says so.

## Smooth transitions

Off by default and experimental. `EqGlide` moves from one curve to the next in 420 ms with a cubic ease-out, in steps of
0.1 dB. Live edits, A/B, calls and output changes apply at once.

## Voice

The microphone button records from the default communications microphone at 16 kHz, for 12 seconds at most. Meanwhile
the preamp drops by 20 dB, so the Windows volume doesn't change. `SpeechEndDetector` ends the recording after about a
second of pause. It compares each 50 ms with the quietest of the last three seconds, so steady music counts as the room.

Whisper tiny.en (quantized, 41 MB) reads the recording through ONNX Runtime, which the assistant already uses. A short
list of the assistant's own words is given to it as earlier text. That matters: on 60 synthetic recordings of 12 phrases
(five voices, three of them Spanish voices reading English) the wrong words fell from 21% to 10%, about the same as the
model twice its size. With music 15 dB below the voice, 48 of 60 recordings gave the same suggestion as the typed phrase.
Most misses came from the Spanish voices. These voices are synthetic: real accents, rooms and microphones are untested.

The global shortcut, Ctrl+Shift+F10, is off by default. It uses the same recorder and model for 8 seconds at most, or 5
without speech. An understood request starts a session at full intensity. The result is dropped if the output changed
meanwhile. Turning the shortcut off cancels the recording and releases the model.

## Adaptive EQ experiment (disabled)

The app does not expose this experiment. Before enabling it, verify whether loopback includes the applied EQ so the detector cannot undo user preferences.

The experiment uses deterministic DSP. It does not train a model on playback. When testing it in development,
NAudio opens WASAPI render loopback on the registered endpoint only.
All applications sharing that output can affect the result. No microphone input, recording file or server
is involved. Editing, calibration and assistant comparison pause analysis. Switching outputs disables it.

The analyzer measures sample peak, RMS and two broad energy ratios in one-second windows. Filter
state is independent per channel. Bass uses a 160 Hz first-order low-pass. Highs use the residual of
a 3.5 kHz low-pass. These approximate ratios need not sum to one. RMS and peak are in dBFS, not LUFS.

| Band | Enter after 3 consecutive seconds | Release after 3 consecutive seconds |
| --- | --- | --- |
| Bass | ≥ 0.62 | < 0.43 |
| Highs | ≥ 0.22 | < 0.12 |

The correction moves by 0.5 dB per second toward −2 or 0 dB, always relative to the uncorrected
chain. Separate thresholds reduce repeated switching near a boundary. Three windows below −55 dB RMS
or four seconds without data clear the correction. Track changes reset the controller.
These are experimental thresholds. Intentional production choices, speech, unusual mixes and device
effects can influence the meter. Loopback may reflect processing already applied to the output.

## Validation before release

Run the core and WPF test projects, then the [audio check](audio-check.md). On each test endpoint,
compare identical passages at matched volume with the feature enabled and disabled. Verify silence,
volume changes, repeated preset changes, rewiring the default output during playback, switching while
calibrating, suspending playback and exiting from the tray. Check CPU and memory of the whole app.
Synthetic tests cannot determine perceived quality, physical speaker response or driver behavior.
