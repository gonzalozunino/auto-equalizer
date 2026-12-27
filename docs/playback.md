# Local listening features

## Signal path

1. Select the genre, a custom preset or the current editor draft.
2. Apply the enabled [My Sound](personalization.md) offsets for the registered default endpoint at
   its saved intensity. Disabling a profile keeps the calibration. Hiding the comparison only affects the UI.
3. Apply the low-volume compensation if enabled.
4. Add the Sound Assistant session, if there is one. Editing a preset leaves it out.
5. Apply any temporary Adaptive EQ cuts. Recompute the safe preamp and cap it at the level before those cuts.
6. Write the ten bands and preamp to Equalizer APO at 0.1 dB resolution. Skip an identical rendered file.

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
The assistant graph and Before use a snapshot of the output including My Sound and low-volume boost,
without any existing session. After applies the suggestion last, just as live sessions do.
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

## Voice

The microphone button records from the default communications microphone at 16 kHz, for 12 seconds at most. Meanwhile
the preamp drops by 20 dB, so the Windows volume doesn't change. `SpeechEndDetector` ends the recording after about a
second of pause. It compares each 50 ms with the quietest of the last three seconds, so steady music counts as the room.

Whisper tiny.en (quantized, 41 MB) reads the recording through ONNX Runtime, which the assistant already uses. A short
list of the assistant's own words is given to it as earlier text. That matters: on 60 synthetic recordings of 12 phrases
(five voices, three of them Spanish voices reading English) the wrong words fell from 21% to 10%, about the same as the
model twice its size. With music 15 dB below the voice, 48 of 60 recordings gave the same suggestion as the typed phrase.
Most misses came from the Spanish voices. These voices are synthetic: real accents, rooms and microphones are untested.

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
