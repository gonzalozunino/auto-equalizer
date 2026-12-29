# Parametric filters

`AutoEqualizer.Core.Parametric` describes exact filters that can play on top of a preset's ten bands. The app doesn't use
it yet: every preset file stays the same.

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
bands together, from 20 Hz to 20 kHz at 44.1, 48 and 96 kHz. `EqPreset.PreampWith` leaves that much room plus the usual
1 dB, and keeps the app's common loudness.

This covers any single tone. A full-scale recording has many at once, and filters also shift their phase, so its peaks can
end up a little above the curve. The 1 dB margin is there for that, not a guarantee.

## Checks

- Eight curves at 44.1 and 48 kHz went through Benchmark of Equalizer APO 1.4.2, with 30 full-scale tones each. The
  largest difference from `ResponseDb` plus the bands was 0.06 dB, and no sample clipped.
- On a real PC, a -6 dB filter at 1 kHz with a Q of 4 measured -6.0 dB on two outputs, captured from Windows while it
  played.
