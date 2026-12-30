# Parametric filters

`AutoEqualizer.Core.Parametric` describes exact filters that play on top of a preset's ten bands. The app uses it for
two things, in one chain: the correction of the headphones and the changes that Sound Assistant makes to one song.

| Type | Equalizer APO | Meaning of the frequency |
| --- | --- | --- |
| Peak | `PK` | Center |
| Low shelf, high shelf | `LSC`, `HSC` | Center: half the gain is reached there |
| Low pass, high pass | `LPQ`, `HPQ` | 3 dB down with a Q of 0.71 |

```csharp
var filters = new ParametricEq([new(FilterType.LowShelf, 105, 4, 0.7), new(FilterType.Peak, 250, -2, 1)]);
string file = ApoConfig.RenderPreset(preset, filters: filters);
```

## Pre-amp

Filters that overlap add up, so the largest single gain isn't enough. A +4 dB low shelf at 105 Hz (Q 0.7) with a +2.5 dB
peak at 70 Hz (Q 1) and a few smaller filters reaches +5.8 dB. `ParametricEq.PeakDb` looks for the highest point of the filters and the ten
bands together, at 44.1, 48, 88.2, 96, 176.4 and 192 kHz. `EqPreset.PreampWith` leaves that much room plus the usual 1 dB,
and keeps the app's common loudness.

- **Whole spectrum.** It covers 0 Hz to half the sample rate. A shelf at 20 Hz or 20 kHz raises mostly what nobody hears,
  but that clips too.
- **Between steps.** It takes 96 steps per octave on a scale where filters keep their shape near half the sample rate, then
  climbs to the top of every peak it finds. A test compares it with a much finer scan of 160 random chains.
- **Loudness.** The filters' effect is added up across each octave, not read at the ten band centers. A narrow filter counts
  only for the part of the band that it touches.

Below 44.1 kHz, as in Bluetooth calls, the curve isn't checked.

This covers any single tone. A full-scale recording has many at once, and filters also shift their phase, so its peaks can
end up a little above the curve. The 1 dB margin is there for that, not a guarantee.

## Headphones

`AutoEqualizer.Core.Headphones` has the corrections, one per model, from OPRA (CC BY-SA 4.0). `tools/make_headphones.py` writes the
list. AutoEq's correction comes first, and among its measurements the order is oratory1990, Rtings, crinacle and the rest.

- An output's name must be a whole model name to match. A similar model can sound very different.
- The filters are saved with the output, so a new list never changes how it sounds.
- They go under everything: they aren't a layer of the preset, and the A/B button and calls leave them out.
- My Sound keeps which correction it was calibrated with, and waits while another one, or none, is in use.
- Calibration matches the loudness of its pairs with the correction on top. If the amount changes later and something moves 2 dB or more,
  My Sound keeps playing and the app suggests calibrating again.
- The amount scales gains. Low and high passes have none, so they play whole, and the window says so.
- What the filters add doesn't depend on the preset, so a chain works out its own curve once and a glide only adds the bands.

## Checks

- Eight curves at 44.1 and 48 kHz went through Benchmark of Equalizer APO 1.4.2, with 30 full-scale tones each. The
  largest difference from `ResponseDb` plus the bands was 0.06 dB, and no sample clipped.
- On a real PC, a -6 dB filter at 1 kHz with a Q of 4 measured -6.0 dB on two outputs, captured from Windows while it
  played.
