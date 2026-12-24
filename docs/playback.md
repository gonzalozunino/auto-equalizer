# Local listening features

## Signal path

1. Select the genre, a custom preset or the current editor draft.
2. Apply the enabled [Sound DNA](personalization.md) offsets for the registered default endpoint at
   its saved intensity. Disabling a profile keeps the calibration. Hiding the comparison only affects the UI.
3. Apply the low-volume compensation if enabled.
4. Apply any temporary Adaptive EQ cuts. Recompute the safe preamp and cap it at the level before those cuts.
5. Write the ten bands and preamp to Equalizer APO at 0.1 dB resolution. Skip an identical rendered file.

Equalizer APO uses a shared configuration. The profile follows the Windows default multimedia output.
Apps routed to other endpoints may have different audio paths. Registration and file access do not prove
that every player passes through the filters.

## Sound assistant

The assistant compares normalized words against a local index of English examples.
It accepts up to three compatible tone changes. Each clause needs a complete example and sufficient
word overlap. It rejects unknown or conflicting clauses instead of applying a partial change.
It is designed for short requests, not unrestricted conversation. Examples include “more bass and
clearer vocals”, “warmer”, “less muddy” and “reduce treble”.

Combined suggestions are limited to ±2 dB per band, scaled by intensity, then clamped to ±12 dB.
The graph shows the preset before personalization. Before and After use the same snapshot, Sound DNA
and low-volume boost. The louder preview receives extra attenuation according to the app's loudness
estimate. A saved preset stores only the new base gains. No personal offsets are baked into the preset.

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
