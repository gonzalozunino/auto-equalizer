# Sound DNA 2.0: learning from saved edits

**Result: don't adopt the new rule as it is.** One genre does bias every other genre today, and the new rule cuts that by 39%
in the held-out traps. But it missed one of the checks fixed in advance: listeners with a shared taste and two favorite genres wait too
long to be understood. The experiment stays in the tests, and nothing in the app changed.

All listeners here are simulated. This says nothing about whether anybody would hear or like the difference.

The plan below was committed before any new rule was written (a6ffd3a), and the rule before it met the held-out
listeners (3111e3a).

## The question

With **Learn from saved presets** on, the app keeps the last 12 saved changes for an output and shifts the factory
presets a little in the same direction. When a genre has fewer than three changes of its own, it uses all of them,
whatever genre they came from. Can one genre bias every other genre, and can that be avoided without giving up on
listeners who do want the same thing everywhere?

## Plan, fixed before tuning

**Rules compared**
- *None*: never learns.
- *Reference*: the current rule, copied into the tests (`ReferenceEstimator`) and checked against the app's own figures.
- *Candidate*: the new rule. It keeps the reference's amounts (mean change times net votes / 12, up to ±1 dB), so it can
  only win by choosing better evidence, not by being bolder or shyer.

**Listeners.** Each one has a known wanted change per genre and band, and saves edits that show it imperfectly.
`Listeners.cs` holds 13 development families and 14 held-out ones, with 400 listeners each. Seeds start at 1,000,000
for development and 77,000,000 for the held-out set. Held-out families use other taste shapes, other noise and other
habits. They run once, after the candidate is final.

**Measures.** The saves are replayed one by one. After each one, all 11 genres and 10 bands are compared with what the
listener wants. A band is *wanted* from 0.5 dB up, and *neutral* below 0.25 dB; anything between is left out. A genre is
*unseen* until it has a saved edit. A band counts as moved from 0.05 dB up. Averages give every listener the same weight,
and differences between rules are paired by listener, with 95% intervals.

**Adoption rule.** The candidate is recommended only if every check passes on the held-out set:
1. In the trap families, the average change on neutral bands of unseen genres is at least 25% lower, and the interval
   of the difference is below zero.
2. The share of wanted bands moved the wrong way is not worse: at most 0.5 points at the top of the interval overall, and at
   most 2 points in any family.
3. In every family with a shared taste and saves in two or more genres: the error on wanted bands grows by 0.10 dB at
   most (top of the interval), bands moved the right way drop by 10 points at most, and the median listener needs at
   most two more saves.
4. Neutral bands in edited genres get at most 0.02 dB worse.
5. The error on tastes that belong to one genre grows by 0.10 dB at most.

**Families that can't decide it.** If every save is in one genre, a listener who wants it everywhere and one who wants
it only there leave exactly the same history. Any rule must fail one of them. Those *ambiguous* families are reported,
not judged, and the price is stated.

## The candidate

Per band, from the last 12 saves:
1. **One genre can't speak for the others.** A genre with three votes of its own uses only those, as today. Otherwise all
   saves vote, but the result counts only if the other genres still lean the same way without the most supportive one. Custom
   presets have no genre and count together as one more.
2. **Copies in a row count twice at most.** Same genre and exactly the same change.
3. **Four votes in a row for one direction replace older ones**, so a real change of taste isn't held back.

At least three net votes are still required, the amounts are the same as today, and so are the limits. Limits are now
applied to all bands together: with a calibration of +2 and 0 dB in the first two bands and +0.5 dB learned for both, the
current rule gives +2 and +0.5, the candidate +2.5 and +0.5.

About 20 variants were tried on the development families only. Asking for two votes outside the strongest genre, or a share of its
votes, reduced transfer further but slowed down shared tastes past the limits. So did capping the votes per genre.

## Rock, step by step

Someone raises the bass by 3 dB on Rock three times (it counts as 2 dB; one of the saves also touches 16 kHz, so they
aren't copies). Change at 31 Hz, before intensity:

| After | Preset | Current rule | Candidate |
|---|---|---|---|
| 3 Rock saves | Rock | +0.50 dB | +0.50 dB |
| 3 Rock saves | Jazz, Pop, any other | **+0.50 dB** | **0 dB** |
| and one Jazz save, +2 dB | Pop | +0.67 dB | +0.67 dB |
| or one Jazz save, -2 dB | Pop | 0 dB | 0 dB |

## Held-out results

Each cell is current rule → candidate. Never learning scores 0 in every column except the error, and never adapts. "Values" counts the
band readings behind each column; there are 400 listeners per family.

| Family | Error on wanted bands, dB | Moved the right way | Moved the wrong way | Neutral bands, edited genres, dB | Neutral bands, unseen genres, dB | Saves to adapt | Values: wanted / edited / unseen |
|---|---|---|---|---|---|---|---|
| **Shared** | | | | | | | |
| shared with small differences by genre | 0.879 → 0.890 | 60.8% → 57.4% | 1.11% → 0.77% | 0.066 → 0.055 | 0.062 → 0.051 | 5 → 5 | 323,148 / 51,978 / 136,868 |
| shared, except one genre wants the opposite | 1.083 → 1.088 | 52.8% → 48.5% | 5.10% → 4.67% | 0.015 → 0.015 | 0.011 → 0.011 | 6 → 7 | 292,138 / 93,058 / 177,982 |
| shared, two favorite genres | 0.920 → 0.985 | 63.6% → 49.6% | 0.00% → 0.00% | 0.009 → 0.007 | 0.008 → 0.004 | 4 → 5 | 209,550 / 30,071 / 164,739 |
| shared, sparse and slow | 1.175 → 1.175 | 22.6% → 22.5% | 0.00% → 0.00% | 0.001 → 0.001 | 0.001 → 0.001 | 4 → 4 | 82,984 / 16,358 / 60,884 |
| shared, partly on custom presets | 0.866 → 0.871 | 69.7% → 68.3% | 0.00% → 0.00% | 0.017 → 0.016 | 0.012 → 0.011 | 4 → 4 | 250,800 / 46,022 / 187,882 |
| shared, interrupted by an opposite burst | 1.096 → 1.083 | 44.2% → 42.2% | 2.24% → 0.02% | 0.029 → 0.018 | 0.020 → 0.012 | 4 → 4 | 272,701 / 71,071 / 179,608 |
| shared, slides slowly to the opposite | 0.782 → 0.768 | 47.1% → 46.0% | 2.90% → 2.46% | 0.074 → 0.071 | 0.073 → 0.068 | 4 → 4 | 273,284 / 194,835 / 406,623 |
| **Ambiguous** | | | | | | | |
| shared, but one genre is all they edit | 0.913 → 1.226 | 64.1% → 5.8% | 0.00% → 0.00% | 0.009 → 0.009 | 0.009 → 0.000 | 4 → never | 208,780 / 17,660 / 176,600 |
| **Traps** | | | | | | | |
| one genre, slips in others | 0.949 → 0.947 | 60.9% → 61.0% | 0.01% → 0.01% | 0.139 → 0.069 | 0.134 → 0.052 | 5 → 5 | 22,920 / 87,146 / 413,878 |
| two related genres, nothing elsewhere | 0.930 → 0.946 | 68.5% → 64.6% | 0.00% → 0.00% | 0.014 → 0.013 | 0.194 → 0.176 | 4 → 4 | 45,696 / 38,457 / 435,783 |
| two genres against a third | 1.174 → 1.172 | 29.5% → 26.6% | 10.00% → 6.43% | 0.012 → 0.012 | 0.057 → 0.049 | 9 → 10 | 68,184 / 52,857 / 394,179 |
| duplicate bursts in two genres | - | - | - | 0.170 → 0.026 | 0.138 → 0.019 | - | 0 / 47,800 / 303,210 |
| no taste, erratic saves | - | - | - | 0.049 → 0.051 | 0.039 → 0.039 | - | 0 / 172,430 / 443,570 |
| moods: runs of one, then the opposite | - | - | - | 0.031 → 0.031 | 0.026 → 0.024 | - | 0 / 162,560 / 453,440 |

Everything stayed within ±1 dB. For the listener who slides to the opposite taste, the wrong direction clears up in 5 saves instead of 6
(median).

| Check | Result | |
|---|---|---|
| 1. Transfer to unseen genres in traps | 0.098 → 0.060 dB, difference -0.038 ± 0.002 (39% lower) | pass |
| 2. Wrong direction, overall | 2.14% → 1.44%, difference -0.70 ± 0.06 points; no family got worse | pass |
| 3. Shared tastes, six of seven families | error +0.011 dB at worst, right way -4.3 points at worst, one more save at worst | pass |
| 3. Shared taste, **two favorite genres** | error +0.064 ± 0.009 dB, one more save, but right way **-14.0 points** (limit -10) | **fail** |
| 4. Neutral bands in edited genres | -0.019 ± 0.001 dB | pass |
| 5. Tastes of one genre | error +0.004 ± 0.001 dB | pass |

**Why it failed.** In that family 75% of the saves are in one genre. In 28,080 of the 28,320 readings that the current rule got
right and the candidate didn't, every save on that band so far came from a single genre. (This was measured afterwards and
doesn't change the verdict.) So the loss is almost entirely the wait for a second genre, which is what stops the transfer in
the first place. Tuning won't remove it.

## What can't be known from these saves

- **Everywhere or only here.** Six Rock saves with more bass look the same from someone who wants it everywhere and
  someone who wants it in Rock. Average error over the 11 genres, for a wish of 2 dB:

  | What they meant | Current rule | Candidate |
  |---|---|---|
  | Everywhere | 1.00 dB | 1.91 dB |
  | Only Rock | 1.00 dB | 0.09 dB |

  What one gains the other loses. The candidate is the better bet only if more than half of the listeners with such a history
  mean Rock alone, and nobody has measured that.
- **A copy or a repeated decision.** The editor moves in whole dB and changes are capped at 2, so honest repeats are often
  identical. Nothing in the data says when each save was made.
- **Starting over or going further.** Three saves of +1 dB may be one wish of +1 dB made three times or a step-by-step +3 dB.
  The simulations assume the first.

## What breaks the candidate

- Eight identical Rock saves, all meant: the current rule learns +1 dB for Rock, the candidate nothing.
- Only custom presets are saved: the current rule learns +1 dB everywhere, the candidate nothing.
- A Rock-only taste and one slip in Pop in the same direction: both spread +1 dB to every genre.
- Two related genres, such as Rock and Metal, that share a taste nobody wants elsewhere: transfer barely improves (0.194 → 0.176 dB).
- Random saves: no real improvement. Both rules find patterns in noise.

## Something to check before the next attempt

According to the reference notes, learning is only applied to untouched factory presets, and saving a genre makes it an edited preset. If so,
a listener rarely hears what was learned from a genre on that same genre, unless they reset it. What they hear is mostly the transfer to
genres they never edited, the very part that is in doubt here.

A better rule needs a better signal more than better arithmetic. The cheapest one is to ask once, when a genre reaches
three agreeing saves: "Use this in every genre, or only in Rock?" That is an idea, not something tested here.

## Trying it from the app's history

The estimator reads the host's changes as they are, oldest first. `history` stands for that list, with a nullable
genre and ten changes in dB already capped at ±2:

```csharp
SoundProfile Learned(SoundProfile calibration, Genre genre, IEnumerable<(Genre? Source, double[] Delta)> history) =>
    ContinuousEstimator.Estimate(calibration, genre,
        history.Select(change => new SavedEdit(change.Source, change.Delta)).ToArray());
```

Invalid data throws an `ArgumentException` rather than producing a correction. An empty history returns the
calibration itself, which is all a reset needs. The estimator remembers nothing between calls, so keeping outputs apart is up to the host,
which already stores one history for each. To use it, `SavedEdit.cs` and `ContinuousEstimator.cs` would move from the tests to
`src/AutoEqualizer.Core/Personalization/Continuous/`.

## Seeing the numbers again

```
dotnet build src/AutoEqualizer.Core -c Release
dotnet test tests/AutoEqualizer.Core.Tests -c Release
dotnet test tests/AutoEqualizer.Core.Tests -c Release --filter "FullyQualifiedName~ContinuousLearning" --logger "console;verbosity=detailed"
```

The last one prints both full tables, with the never-learning baseline. The held-out listeners have now been seen: a new
rule needs new ones.
