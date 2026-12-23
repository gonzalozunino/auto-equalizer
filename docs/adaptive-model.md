# Adaptive EQ model (experimental)

`AutoEqualizer.Core.AdaptiveModel` guesses whether the last seconds of sound have a lasting excess of bass or highs. It
is an offline experiment: nothing in the app uses it.

**Latest result: one rule beats the fixed rules on simulated sound.** Keeping the fixed rules and letting 15 different
tracks overrule them finds more treble faults (30% against 18%), with no more false activations and no bass faults lost,
on 40 families that nothing had been tuned on. Bass doesn't clearly improve. It met every condition set beforehand on two such sets.
The gain is modest, takes about 15 songs, and hasn't been tried on real music, so the next step is a test with real songs,
not switching it on. See [The search for a better rule](#the-search-for-a-better-rule).

**The single-track model is a no-go.** On source families it had never seen, the model turned on for 8 of 40 balanced sources, and
the fixed thresholds for 2 of 40. It finds more treble faults (76 of 120 against 18) but fewer bass faults (51 against
84), it is slower, and its confidence doesn't say when it is wrong. The main obstacle is not the model: the four
measurements describe a boomy speaker and a deliberately bass-heavy song in the same way.

**Deciding from the average of several tracks is a no-go too.** Ten tracks find far more faults than the fixed rules on new
families: 100% against 63% for bass, 81% against 13% for treble. But they also turn on for 36% of the tracks on a healthy
device, against 17%, and for nearly every track of a listener who likes bass-heavy or bright music. Learning isn't what
helps: plain rules over the same ten tracks do about as well. See [Several tracks on one device](#several-tracks-on-one-device).

## Using it

```csharp
using AutoEqualizer.Core.AdaptiveModel;

var predictor = new TonePredictor();               // No state: one instance can serve every thread.
TonePrediction p = predictor.Predict(lastFrames);  // SpectrumFrame, one per second, oldest first. Uses the newest 8.
```

- `BassExcess` and `HighExcess` go from 0 to 1. The model was tuned to be read as "yes" from **0.5**. They are neither
  gains nor calibrated probabilities, and the model never suggests a boost.
- `Confidence` is how far the scores are from the undecided zone, times the seconds of history over 8. It is **0** in
  the undecided zone, which is where most sound falls. It doesn't measure how likely the model is to be right.
- `(0, 0, 0)` is an abstention. Undecided is different: the scores are there, with no confidence. This lets a host turn
  a correction off at a lower score than the one that turned it on. The evaluation uses 0.28 for bass and 0.05 for
  highs, which is 4 dB under the "yes" point. Turning it off right under 0.5 made corrections switch on and off.

It abstains when, within the newest 8 frames:

| Reason | Limit |
| --- | --- |
| Too short | Fewer than 3 frames since the last silent one |
| Silent | `RmsDb` of -55 or less. Such a frame starts the count again |
| Malformed | Any NaN or infinity, a level outside -200 to 12 dB, a share outside 0 to 1, or a peak under the RMS |
| Not a mix | Peak under 3.5 dB over the RMS (a bare tone, a square wave), or shares that add up to more than 1.05 |
| Erratic | A band moves by more than a factor of 12 within the newest 3 seconds, or of 4.5 per second on average |
| Unfamiliar | The median bass or high to mid ratio is outside what training covered |

One malformed frame causes abstention until it leaves the window. Digital silence gives minus infinity and 0/0 with the
formulas below, so **a host should report it as -200 dB with both shares at 0**; otherwise the model stays quiet for 8
seconds after every gap instead of 3. A sudden drop in level can also push a share over 1 for one second, because the
filters are still ringing.

## The measurements

Per second of interleaved float PCM, without mixing down to mono. Each channel has its own `low` and `mid`, which start
at 0 and carry over from one second to the next. For each sample `x`:

```
low += (1 - exp(-2*pi*160/rate))  * (x - low)
mid += (1 - exp(-2*pi*3500/rate)) * (x - mid)

total   = sum of x^2 over all channels      BassShare = sum of low^2 / total
RmsDb   = 10*log10(total / sample count)    HighShare = sum of (x - mid)^2 / total
PeakDb  = 20*log10(max |x|)
```

The filters are gentle, so the shares overlap and don't add up to one. `HighShare` also depends on the sample rate: the
filter passes at most 57% of the energy at 44.1 kHz, 60% at 48 kHz and 78% at 96 kHz. In the test the median went from
0.039 to 0.052 between 44.1 and 96 kHz with the same notes.

## The model

Each band is compared with the mids, `ln(share / (1 - BassShare - HighShare))`, so an excess in one band neither hides
nor fakes an excess in the other. The input is the median over the window or the lowest of the newest 3 seconds,
whichever is lower, so a peak of one or two seconds can't trigger it. One logistic regression per band turns that number
into a score. That is two learned numbers per band, plus the limits of the "no" answer and of the familiar range, all in
`ToneModel.Learned.cs`. RMS and peak only decide whether a window is usable.

With one input per band, the model is in effect a smoothed threshold on a ratio. Adding the other band to the regression
found more faults in validation, but by reading dull highs as too much bass, so it was left out.

## The experiment

All sound is generated by `tools/adaptive-model` from notes and noise. The right answer comes from what was done to a
source, never from a measured share: a shelf boost of 6 dB or more is a fault, 2 dB or less isn't, and anything between
is ambiguous and left out of the scores.

| | Training | Validation | Test |
| --- | --- | --- | --- |
| Balanced | band, pulse groove, speech, noise texture, plucks | arpeggio, organ, narration | waltz, FM keys, drone and shaker, dialogue, hits |
| Bass-heavy on purpose | bass groove | sub line | bass solo |
| Bright on purpose | bright percussion | shaker and strings | cymbals |
| Bare tones | | two tones | bells |
| Seeds | from 1000 | from 200000 | from 300000 |

Families and seeds were split first and variants made afterwards, so no source appears twice. Validation chose the
inputs and the off levels. The "yes" point allows at most 1% false windows in every balanced family of training and
validation. The test families were run after all of that was settled, and nothing was tuned afterwards.

Mixes that are bass-heavy or bright on purpose are left out of the fit and only used to measure. Sparing them too would
have left 0% of the bass faults and 1.4% of the treble faults detected in validation.

## Results

Test families, 48 kHz, streams of 30 seconds. The full tables are in
[results.md](../tools/adaptive-model/results.md). "Re-tuned thresholds" is the fixed rule with its on levels moved to
0.689 and 0.101, set on the same data as the model.

| | Fixed thresholds | Re-tuned thresholds | Model |
| --- | --- | --- | --- |
| False activations, balanced sources | **2 of 40** | 4 of 40 | 8 of 40 |
| Bass faults found, +6 to +12 dB | **84 of 120** | 56 of 120 | 51 of 120 |
| Bass precision | 98% | 100% | 100% |
| Treble faults found, +6 to +12 dB | 18 of 120 | 66 of 120 | **76 of 120** |
| Treble precision | 100% | 94% | 87% |
| Bass-heavy on purpose, activated | 8 of 8 | 5 of 8 | 5 of 8 |
| Bright on purpose, activated | 1 of 8 | 8 of 8 | 8 of 8 |
| Median time to find +9 dB, bass / highs | 3 / 3 s | 5 / 3 s | 7 / 5 s |
| Streams that switched on, off and on after a 2 dB cut | 0 | 0 | 4 |

- **All 8 false activations are one family**, short percussive hits, whose highs are naturally strong. The model saw
  nothing like it before. This is what a new kind of music could do.
- **The gain in treble is mostly where the threshold sits**, not the model: moving the threshold gets most of it, with
  half the false activations.
- **Confidence misleads.** On the test families, scores with a confidence between 0.25 and 0.5 were right 23% of the time.
- **It hardly ever says "no".** It was undecided in 71% of the seconds of unchanged balanced sources and abstained in 9%.
- **No detector was triggered by a short spike or alternating extremes** that wasn't already on without them, except the
  re-tuned thresholds, once.
- In validation, 6 of 24 streams with +9 dB of highs switched on, off and on with the model, and none with the thresholds.

## Limits

- Synthetic sound only. The usual levels of each family are guesses about ordinary mixes, and they decide how often a
  threshold is right. None of these numbers predict results on real music, and none show an audible improvement.
- Five balanced test families are few. The 8 sources of a family are alike, so 40 sources are far from 40 independent
  tries.
- Sound with little bass of its own is out of reach: no detector found a +9 dB bass fault in dialogue.
- The model can't tell a fault from a choice. No threshold on these four numbers can.

## Several tracks on one device

One song is bass-heavy because someone wanted it so, but a tilt added by the playback chain raises every song. This
second experiment tests whether several tracks on the same output device can tell the two apart. Everything is in
`tools/adaptive-model`, plus two internal classes in the core that nothing uses, `TrackSummary` and `TrackWindow`.

**How it decides.** Each track gives one estimate per band, the median of its seconds, if at least 10 were usable. The
last 3, 5 or 10 *different* tracks weigh the same and are combined by median or by trimmed mean (without the highest and
lowest fifth). A repeated song replaces its own estimate. Changing the device forgets everything. Three kinds of evidence:

- *Rules*: the bass and high shares, as in the fixed rules. No learning.
- *Predictor*: the scores of `TonePredictor`.
- *Learned*: a logistic regression of its own on both combined ratios and on how much the tracks differ.

**How it was tested.** Sessions of 30 tracks of 30 seconds: mixed listening (80% balanced, 10% bass-heavy and 10% bright
on purpose), one family, a change of family, one or four songs on repeat, quiet passages, silent tracks, and listeners
who mostly play bass-heavy or bright music. A fault is the same boost on every track. The simulated host cuts 2 dB while
a detector is on. The regressions were fitted on the training families, and on levels were set on training and validation
families so that each detector had the same false activations there as the fixed rules. The candidate, plain rules over
the trimmed mean of 10 tracks, was picked there too. Ten **new families**, written before any of this was run, gave the
numbers below. The test families of the first experiment were run as a second check.

### Results on the new families

Share of tracks, out of 4,000 per false rate and 8,000 per recall (+6 and +9 dB together), with 95% intervals from
drawing the families again. All 18 variants are in [results-tracks.md](../tools/adaptive-model/results-tracks.md), and the
second check in [results-tracks-earlier.md](../tools/adaptive-model/results-tracks-earlier.md).

| | False, bass or highs | Bass faults found | Treble faults found |
| --- | --- | --- | --- |
| Fixed rules | **17%** (10 to 29) | 63% (36 to 90) | 13% (10 to 16) |
| Re-tuned rules | 20% (15 to 22) | 49% (22 to 81) | 45% (21 to 65) |
| Single-track `TonePredictor` | 22% (17 to 26) | 41% (16 to 72) | 63% (36 to 88) |
| Rules, 10 tracks (candidate) | 36% (4 to 94) | **100%** (95 to 100) | 81% (37 to 98) |
| Learned, 10 tracks | 28% (6 to 74) | **100%** (98 to 100) | **93%** (56 to 100) |

| With on levels moved to match the fixed rules' false activations, bass / treble found | New families | Earlier families |
| --- | --- | --- |
| Rules, 3 tracks, median | 87% / **7%** | 89% / 32% |
| Rules, 5 tracks, trimmed mean | 94% / 26% | 91% / 46% |
| Rules, 10 tracks, trimmed mean | 99% / 63% | 98% / 69% |
| Learned, 10 tracks, trimmed mean | 100% / 86% | 95% / 73% |
| Fixed rules | 63% / 13% | 68% / 17% |

The second table is for analysis only: it sets the levels on the test data itself, which a real detector can't do.

### What it means

- **More tracks do carry more evidence.** At the same rate of false activations, 10 tracks beat the fixed rules in both
  bands. With 3 tracks and new families, treble gets worse than with the fixed rules.
- **The level doesn't carry over to new music.** Set to match the fixed rules on the tuning families, the candidate had
  twice their false activations on the new ones. The interval, 4% to 94%, says that it depends almost entirely on what
  is played. One wrong decision then lasts for many tracks.
- **Taste looks like a fault.** With 70% bass-heavy songs on a healthy device, the candidate was on for 100% of the
  tracks and the fixed rules for 76%. With 70% bright songs, 97% against 2%. A median can ignore a few odd songs, not a
  preference.
- **Learning adds little.** At matched rates it found more treble (86% against 63%, 73% against 69%) and about the same
  bass (100% against 99%, 95% against 98%). It did cut the wrong band less often: bass was cut in 1% of the tracks with a
  treble fault, against 13% for the candidate and 11% for the fixed rules.
- **It is slow.** Ten songs of 3.5 minutes are 35 minutes before the first decision; the fixed rules need seconds or a few
  tracks. When a +9 dB bass fault went away, the candidate took 14 tracks to let go, and in 64 of 200 sessions it never
  did in the remaining 18. A device change resets it at once.
- **Few songs on repeat never reach 10 different tracks**, so it does nothing there: no false activations and no recall.
- **Cost is no obstacle.** On a 2.8 GHz Xeon, about 0.3 µs per second of sound for `TonePredictor`, 0.03 µs for the two
  summaries, and 1 µs per track. 8.6 KB per device, and no allocations once running.

### Decision

The rule was: no more false activations than the fixed rules, in mixed and in any other listening, no recall lost in
either band, and a clear gain in one. **The candidate gains recall in both bands and fails on false activations, so it is
a no-go.** The learned variant fails in the same way.

The search below avoids that failure by asking for more. Another idea hasn't been tried: comparing each track with what is
usual for its genre, which the app already looks up.

Beyond the limits above, sessions here are drawn at random from 10 families with 12 songs each, tracks last 30 seconds,
and a fault is always a shelf of the same shape. **A loopback capture is taken before the speaker, so it can never hear a
boomy speaker**, whatever the number of tracks. It can only find a tilt added earlier, such as sound enhancements or
another equalizer. Judging the speaker itself would take a microphone, or the listener's ears, as the A/B sound profile
does.

Three more measurements within a song were tried as well: the share under 60 Hz, the share from 160 to 500 Hz, and how
much the bass moves within a second. The first and the last still ranked deliberate bass over real faults. The second did
slightly better than chance (0.58), which is too little to act on.

## The search for a better rule

The rule for adoption stayed as it was, and got stricter: it now also looks at each band on its own in every kind of
listening. It was written down in [search.md](../tools/adaptive-model/search.md) and committed, together with 50 new
**sealed families** that no attempt could see, before the first attempt. Each attempt drew its own random half of the 69
development families to set its levels, and was checked on the other half.

| Attempt | Idea | On the other half: conditions failed, of 47 | Bass found | Highs found |
| --- | --- | --- | --- | --- |
| 1 | 10 tracks, the median overrules the fixed rules | 0 | 53% (53%) | 21% (21%) |
| 2 | 10 tracks, one of the lowest instead of the median | 2 | 50% (49%) | 19% (19%) |
| 3 | 5 tracks | 7 | 82% (69%) | 13% (14%) |
| 4 | 15 tracks | 5 | 59% (51%) | 15% (16%) |
| 5 | 15 tracks, bass only, tuned with room to spare | 1 | 55% (55%) | 18% (18%) |
| 6 | 15 tracks, only if they differ enough | 4 | 63% (57%) | 49% (16%) |
| 7 | The same, tuned with more room to spare | 0 | 69% (63%) | 15% (15%) |
| **8** | The same, the very lowest track, room in between | 0 | 54% (54%) | 28% (13%) |
| 9 | Attempt 8 again on another half | 0 | 64% (60%) | 49% (17%) |

In brackets, the fixed rules on the same families. Each row has other families, so compare with the brackets and not
between rows. The full output is in [results-search-attempts.txt](../tools/adaptive-model/results-search-attempts.txt).

**The rule.** The fixed rules keep running as they are. For each band, the last 15 different tracks on the device can
overrule them:

- *On* if even the lowest of the 15 tracks has a lot of that band, **and** the tracks differ enough from each other. A
  fault raises every track by the same amount, so the lowest one goes up and the differences stay. A taste leaves some
  normal tracks, and the lowest one stays down. Without differences, as in an album or one genre, "all of them have a lot"
  says nothing, so the fixed rules decide.
- *Off* for highs, if the lowest track has very little.
- Otherwise, with fewer than 15 different tracks, or after a change of device, it is exactly the fixed rules.

Asking for differences is what made it work: it came in with attempt 6, the first to find far more treble faults.
Attempts 1, 7, 8 and 9 met conditions 1 to 4, but attempt 1 gained 0.3 points at most and was set aside. Attempt 8 was
chosen before opening the sealed families, because it met them in all 24 redraws of the development families. Attempt 9
found more, but failed in 3. The redraws include families that each attempt was tuned on.

### Results on the sealed families

Run once. Mixed listening, 4,000 tracks per false rate and 8,000 per recall (+6 and +9 dB together), and 95% intervals of
the difference. Every table is in [results-search.md](../tools/adaptive-model/results-search.md).

| | Fixed rules | With 15 tracks | Difference |
| --- | --- | --- | --- |
| **Generated, 40 families** | | | |
| False, bass or highs | 9.4% | 9.2% | 0 (-1 to 0) |
| Bass faults found | 42% | 43% | +2 (0 to +5) |
| Treble faults found | 18% | 30% | **+12 (+6 to +17)** |
| **Written by hand, 10 families** | | | |
| False, bass or highs | 12.3% | 12.3% | 0 (0 to 0) |
| Bass faults found | 39% | 42% | +3 (0 to +6) |
| Treble faults found | 23% | 29% | **+6 (0 to +11)** |

All 47 comparisons pass in both sets, and so does the clear gain, in highs. In the set written by hand it passes by very
little: the interval starts at 0.1 points.

### What to keep in mind

- **It is safe because it seldom overrules.** The fixed rules' own mistakes stay: on a healthy device, someone who plays
  70% bass-heavy music still gets the cut in 60% and 72% of the tracks.
- **Bass doesn't clearly improve.** Its interval starts at zero, and an independent check on 40 more generated families
  found no gain at all in bass, and +13 points (+8 to +19) in highs. The clear gain is in highs, mostly for +9 dB (43% against 25%,
  and 38% against 27%). In the set written by hand it found no more +6 dB treble faults than the fixed rules.
- **It needs 15 different songs**, about 53 minutes. It does nothing for one genre, one family or songs on repeat.
- **It lets go later.** When a +9 dB treble fault goes away, half of the cuts last 2 more tracks or longer in the generated set, and
  5 of 88 were still on after 10. The fixed rules let go at once. A change of device resets it.
- **It isn't machine learning.** Three numbers for bass and four for highs, set by trying a grid.
- The generated sealed families come from the same generator as 40 of the development ones, with other seeds. The ones
  written by hand don't, but there are only 10. The sealed sets are used up: another version needs new ones.
- Averages over 10 tracks still find much more than this rule. They fail because they take taste for a fault.

### Decision

**It meets the rule for adoption, on simulated sound only.** That is enough to try it on real, licensed music with known
boosts, and not enough to switch it on in the app. Until then, production stays as it is.

## Running it again

```
cd tools/adaptive-model
dotnet run --no-cache -c Release adaptive-model.cs -- train                # Writes ToneModel.Learned.cs. About 1 minute.
dotnet run --no-cache -c Release adaptive-model.cs -- evaluate validation  # For trying things out.
dotnet run --no-cache -c Release adaptive-model.cs -- evaluate             # Test families. Writes results.md.

dotnet run --no-cache -c Release adaptive-model.cs -- tracks tune              # Writes tracks.txt. About 1.5 minutes.
dotnet run --no-cache -c Release adaptive-model.cs -- tracks evaluate tuning   # For trying things out.
dotnet run --no-cache -c Release adaptive-model.cs -- tracks evaluate          # New families. Writes results-tracks.md. 2 minutes.
dotnet run --no-cache -c Release adaptive-model.cs -- tracks evaluate earlier  # Writes results-tracks-earlier.md.
dotnet run --no-cache -c Release adaptive-model.cs -- tracks cost              # Time and memory on this computer.

dotnet run --no-cache -c Release adaptive-model.cs -- search 8        # One attempt, 1 to 9: up to 6 minutes, and 10 more the first time.
dotnet run --no-cache -c Release adaptive-model.cs -- search compare  # Attempts 7 to 9 on 24 redraws of the families.
dotnet run --no-cache -c Release adaptive-model.cs -- search final    # Sealed families. Writes results-search.md. 1 minute, 10 the first time.
```

It needs the .NET 10 SDK and nothing else. Keep `--no-cache`: without it, .NET may reuse a build from before the model
changed. `train` also prints the re-tuned thresholds, which are copied by hand into `lib/Detectors.cs`. Two runs on Linux
x64 wrote identical files; other systems may differ in the last digit. The ordinary tests don't train or evaluate.
