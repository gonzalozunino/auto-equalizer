# Loudness matching

Louder tends to sound better, so the two sides of a comparison must be equally loud. `PlayMatched` estimates how loud each one is
in the music that plays and turns the louder one down. It never raises a side, so none goes over the pre-amp that leaves room
for its biggest boost.

## Where the estimate comes from

| What is known | Estimate |
|---|---|
| Nothing: **Listen to your music** is off | Typical music, `EqPreset.LoudnessChange` |
| The passage: it was heard just before the comparison | Its ten bands, `SongListener.Recent` |
| Later rounds, which repeat the seconds that follow | Halfway between that passage and the whole song |
| The song but not the passage | The whole song |
| The app's own sample | The sample, measured once |

For measured music, `MeasuredMusic` adds up the energy along the curve that Equalizer APO draws, with the weights of
ITU-R BS.1770 and any parametric filter on top. Between two bands the spectrum is taken to fall as typical music does.

The passage costs nothing extra. The listener already measures the song, and it now also keeps the ten band levels of the last
four seconds, as numbers. It doesn't listen during the comparison, and it uses no microphone, recording or network.

## Before and after

Simulation, not real playback and not a listening test. 89 whole songs with free licenses (FMA) were read by the app's own code
up to a random moment, where a comparison opens. Each side's curve was then applied to the next four seconds that would repeat,
and measured as BS.1770 says. The table has what is left over between both sides, in LU: the median, what 90% of the songs stay
under, and how many stay within 0.5 LU.

First round, with the passage that was just heard:

| Comparison | Not listening | Listening, before | Listening, now |
|---|---|---|---|
| My Sound, bass ±6 dB | 1.54 / 4.47 / 13% | 1.26 / 3.12 / 17% | 0.16 / 0.51 / 90% |
| My Sound, presence ±6 dB | 1.39 / 3.46 / 25% | 1.01 / 2.17 / 21% | 0.10 / 0.38 / 97% |
| My Sound, treble ±6 dB | 0.89 / 1.30 / 21% | 0.28 / 1.54 / 65% | 0.05 / 0.17 / 98% |
| Rock against Default | 0.53 / 1.62 / 46% | 0.28 / 0.71 / 82% | 0.07 / 0.18 / 99% |
| 125 Hz, +3 against +8 dB | 0.87 / 1.80 / 36% | 0.27 / 0.83 / 76% | 0.12 / 0.32 / 97% |
| All | 0.96 / 3.03 / 28% | 0.45 / 1.94 / 52% | 0.09 / 0.34 / 96% |

Later rounds repeat seconds that weren't heard yet:

| All comparisons | Listening, before | Listening, now |
|---|---|---|
| Second round | 0.46 / 1.91 / 53% | 0.26 / 1.05 / 71% |
| Third round | 0.40 / 1.92 / 55% | 0.25 / 1.14 / 70% |
| Fourth round | 0.46 / 2.05 / 52% | 0.32 / 1.44 / 66% |

These use My Sound's strongest contrast in every round. The real test narrows it to ±1.5 dB, and what is left over with it.

With the app's own sample, the three strongest contrasts went from 1.85, 0.65 and 1.36 LU to 0.06, 0.19 and 0.22.

## On a real computer: not confirmed

An independent check with Spotify on the Realtek speakers of one laptop recorded the output and measured both sides
(EBU R128). First rounds of My Sound:

| Song | Contrast | Left over, in LU | With the estimate for typical music |
|---|---|---|---|
| 1 | Bass | 1.2 | 2.0 |
| 2 | Bass | 1.3 | 0.1 |
| 3 | Bass | 1.6 | 1.0 |
| 4, twice | Bass | 1.2 and 1.6 | 1.2 and 0.8, the other way |
| 5 | Presence | 0.7 | 0.5 |

The last column is worked out from the pre-amps in the log, not measured. So the simulation doesn't hold on that output, and
these few rounds don't show that measuring the song helps there.

- **The passage or the song was used.** In a first round, the estimate for typical music always gives the same two pre-amps, -7.8
  and -3.6 dB for bass. The log has others for each song.
- **It misses in one direction.** The side with more bass was quieter than estimated in every bass round, and so was the one with
  more treble in both treble rounds (1.1). The one with more presence was louder. A wrong passage would miss both ways.
- **Something plays after the equalizer.** The app's own sample, which is known exactly, came out about 4.4 dB louder than its
  pre-amp and curve allow. A laptop's own speaker tuning would do that, and one that raises the mids would also explain the
  direction and the size of the misses. That is the likely cause, not a proven one: a compressor could do part of it.

`PlayMatched` can't know about it: it only sees the music and its own curve.

### The log

`dotnet publish src/AutoEqualizer -p:ComparisonLog=true ...` makes a build that writes `comparison-log.jsonl` beside the
program. It needs a 48 kHz stereo output. No other build has this code. It keeps numbers only: no audio and no song names.

- `play`, when a side starts: which estimate was used (`passage`, `passage+song`, `song`, `typical` or `sample`), its bands and how
  old they are, where the passage starts, where the player says it is, the gains, the pre-amp, the cut and the estimated loudness of both sides.
- `heard`, when it ends: each capture discards its first 450 ms after the switch. Bands and loudness now
  come from that side alone. `inputSeconds` and `seconds` count non-silent time in the player and output.
  `usable` requires at least three seconds on each. Shorter sides have no `added` estimate.
- Compare the **shape** of `bandsBefore` with `bandsUsed` after removing a common offset. The former averages
  FFT power per window, while the latter may sum windows. Older logs used rolling four-second bands that
  could include the previous side.
- `added` is the output minus the predicted spectrum including preamp. Weight the input power at each FFT
  frequency by the graphic and parametric curves before summing each octave. For example, on a 0 to +6 dB
  slope from 1 to 2 kHz, a 1350 Hz tone gains about 2.6 dB. Subtracting the center gain would misattribute
  that entire change to the output.

The captures have independent clocks. Output includes other apps. Ignore bands with little input energy.
Even usable rows cannot establish that a driver, compressor or speaker caused a residual. Repeat the same
passage with other apps silent and compare multiple levels before inferring a fixed correction.

### Initial check of pre-change logs

Three Spotify runs had 5, 14 and 2 repeated observations respectively. The absolute differences between
sides were 0.60, 0.35 and 0.50 LU despite a predicted tie. These were repeated passages, not independent songs.
Using the second run's residual to predict the first increased its input-adjusted error from 0.58 to 0.64 LU.
There is no consistent basis here for a global gain adjustment. Repeat with the new diagnostic before tuning playback.

## What was wrong

- The share of loudness of each band came from one set of songs and the measurement was made against another spectrum, so a
  measured song started from the wrong place.
- Each band counted as if its whole octave had its gain, while Equalizer APO draws a slope to the next one.
- A song isn't the same all along, and four seconds of it can have much more or less bass than the rest.

## What stays as it was

- **Without listening.** Following the curve didn't help here: the bass contrast got worse (1.63 to 2.06 LU in the median) and the
  total stayed the same. Songs differ too much for one average, so no better constant will fix it. The accurate options
  are the app's own sample or **Listen to your music**.
- **The pre-amp of every preset,** outside comparisons.
- **Measuring the later passages while they play** would bring them close to the first round. It means listening during the
  comparison and changing the level between two repeats of the same side, so it was left out until the rest is checked on a real
  computer.
