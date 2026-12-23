# Personal sound profile

`AutoEqualizer.Core.Personalization` turns 12 A/B choices into a gentle ten-band tone correction that can be added to
any preset. It only does arithmetic in memory: it doesn't play, record, store or send anything, and the app doesn't
use it yet. It learns a taste in tone. It is not a hearing test.

## Using it

```csharp
using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization;

var session = new PreferenceSession(seed: Random.Shared.Next());
while (!session.IsComplete)
{
    PreferencePair pair = session.NextPair();      // The same pair until it is voted.
    PreferenceVote vote = await AskUser(pair.A, pair.B); // Your UI: play both, return A, B or NoDifference.
    session.Vote(vote);
}
SoundProfile profile = session.Finish();

// Save profile.Version and profile.OffsetsDb per device. Later:
var saved = new SoundProfile(version, offsetsDb);  // Throws ArgumentException if the data is invalid.

// Order matters: profile, then low-volume boost, then one new preset, which works out the pre-amp.
double[] gains = saved.Apply(preset.Gains, intensity: 0.5);
var final = EqPreset.Create(preset.Genre, LowVolumeBoost.Apply(gains, boost));
```

- To cancel, drop the session. Profiles already made never change.
- The profile is optional: intensity 0 returns a copy of the gains exactly as they were.
- `PreferenceSession.TotalRounds` (12) is there for a progress display, and `SoundProfile.IsNeutral` tells whether
  there is anything to apply.
- Calls out of order throw `InvalidOperationException`: voting without a pair or twice, asking for a pair after the
  end, finishing early. An unknown vote throws `ArgumentOutOfRangeException` and leaves the pair open.
- `SoundProfile` checks its input: exactly ten offsets, each from -3 to +3 dB, neighbors at most 2 dB apart, no NaN or
  infinity, version 1. `Apply` also rejects gains outside ±12 dB and intensities outside 0 to 1.
- `System.Text.Json` can write and read a `SoundProfile` as is; invalid data throws while reading. The extra `IsNeutral`
  it writes is ignored on reading.
- A session is meant for one thread.

## How it works

Twelve votes can't support ten separate preferences, so there are three: bass, presence (around 2 kHz) and treble.
Each is a wide curve, and any mix of them within the range used stays smooth and within ±3 dB. In dB per dB of taste:

| Hz | 31 | 62 | 125 | 250 | 500 | 1k | 2k | 4k | 8k | 16k |
|---|---|---|---|---|---|---|---|---|---|---|
| Bass | 1 | 1 | 2/3 | 1/3 | 0 | 0 | 0 | 0 | 0 | 0 |
| Presence | 0 | 0 | 0 | 0 | 1/3 | 2/3 | 1 | 2/3 | 1/3 | 0 |
| Treble | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 1/3 | 2/3 | 1 |

The session keeps a table of 1,331 possible listeners: every combination of the three tastes from -2.5 to +2.5 dB in
half-dB steps. Before any vote, "no taste in this tone" is 1.5 times as likely as all the other strengths of that tone
together, and mild tastes are likelier than strong ones (this is a small Bayesian estimate).

1. **Ask.** The average listener is the current estimate. A pair is that estimate with one tone 1.25 dB up in one
   version and 1.25 dB down in the other. Each tone comes up four times.
2. **Learn.** Listeners whose taste is closer to the chosen version become more likely, the others less. Curves are
   compared with their estimated loudness taken out, because A and B play equally loud: what the listener hears is the
   balance between bands. A 5% chance of a slip is allowed for on each side, so no single vote rules anybody out.
3. **Adapt.** The next pair is built around the new estimate.

For example, a listener who only cares about bass and always picks more of it is asked to compare these amounts at 31 Hz
(seed 1): +1.3 or -1.3 dB, then +1.6 or -0.9, +1.8 or -0.7, and +2.2 or -0.3. One who picks more the first time and less
the second gets +1.3 or -1.2 as the third question: the estimate moved back.

**Thin evidence.** Because "no taste" starts out ahead, one vote barely moves the estimate, whichever round it falls in.
It takes several votes that agree to build a correction, and votes that contradict each other leave it near zero.

**No difference** counts as half a vote for each version, so the listeners with no clear favorite in that pair become more
likely. Before any other vote the two versions mirror each other around flat, so twelve ties leave an estimate under
0.001 dB, which rounds to exactly ten zeros.

**Position bias.** The seed decides the order of the questions and which version is A. Within each tone, the turned-up
version is A, B, B, A or the reverse, so always answering the same letter nearly cancels out.

**Loudness.** Pairs use the pre-amp of `EqPreset`, so A and B have the same estimated loudness. Gains are already in
tenths of a dB, so `ApoConfig.RenderPreset` only rounds the pre-amp. This is the app's estimate for typical music, not a
LUFS measurement of the song being played, and the pre-amp margin is not an absolute guarantee against clipping.

## Results with simulated listeners

Each listener has a hand-drawn target curve that is not a mix of the three tones above, and picks whichever version is
closer to it. Distance is the RMS difference over the ten bands after evening out the volume of both curves. Offsets
are for seed 1; "left" is the distance remaining compared with Flat, over 100 seeds. All sessions take 12 rounds.

| Listener | 31 | 62 | 125 | 250 | 500 | 1k | 2k | 4k | 8k | 16k | Distance, Flat | Distance, profile | Left: average / worst |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Warm and dark | 2.0 | 2.0 | 1.3 | 0.7 | -0.2 | -0.3 | -0.5 | -0.8 | -1.2 | -1.5 | 1.60 dB | 0.43 dB | 27% / 30% |
| Lean and bright | -2.0 | -2.0 | -1.4 | -0.7 | 0.2 | 0.3 | 0.5 | 0.8 | 1.1 | 1.4 | 1.70 dB | 0.59 dB | 34% / 37% |
| Forward voices | -1.8 | -1.8 | -1.2 | -0.6 | 0.6 | 1.2 | 1.8 | 1.2 | 0.6 | -0.1 | 1.22 dB | 0.31 dB | 23% / 26% |

Other listeners have a taste in a single tone, and answer "No difference" when the two versions are within 0.05 dB RMS
of being equally close to it. Each row covers both directions and 100 seeds per direction:

| Taste | Bass, left on average | Presence | Treble | Sessions that ended farther than Flat |
|---|---|---|---|---|
| None | exactly zero | exactly zero | exactly zero | 0 of 100 |
| 0.2 dB | 59-62% | 58% | 46-48% | 0 of 600 |
| 0.5 dB | 47% | 37-38% | 33% | 0 of 600 |
| 1 dB | 36-37% | 27-28% | 22% | 0 of 600 |
| 2 dB | 30-31% | 21-22% | 15% | 0 of 600 |

- **Worst loudness difference within a pair:** under 0.0001 dB as calculated and 0.10 dB after rounding as in
  `RenderPreset`, over 200 seeds and seven ways of voting (16,800 pairs).
- **One stray vote among eleven ties:** at most 0.2 dB in any band, for either answer, in any of the 12 rounds.
- **Contradictions:** a listener who reverses every second answer to each question gets a correction of 0.16 dB RMS on
  average, against 1.23 dB for a steady one.

To see these numbers again:

```
dotnet test tests/AutoEqualizer.Core.Tests -c Release --logger "console;verbosity=detailed"
```

## Known limits

- **Random answers still give some correction:** 0.44 dB RMS on average, against 1.23 dB for steady ones. Twelve votes
  aren't enough to tell a run of lucky guesses from a mild taste. The UI should let the user compare the result and
  discard it.
- **Small tastes and narrow ones are missed.** Three wide tones can't describe a single resonance, and strong tastes are
  underestimated on purpose: the strongest offset learned in the tests was 2.1 dB.
- **Very faint tastes can end slightly farther than Flat.** With a taste of 0.1 dB, 25 of 600 simulated sessions did, by
  0.03 dB RMS at most. With listeners who notice any difference at all, 272 of 600 did, by 0.05 dB at most. Offsets are
  in tenths of a dB, so they can't follow anything that small.
- **Some combinations play quieter.** When a profile raises a band the preset already boosts, the pre-amp makes room for
  it first. With learned profiles at full intensity, 35 of 297 combinations with the shipped presets were more than
  0.2 dB quieter than the common loudness, and the worst was 1.91 dB (Electronic). With profiles at the ±3 dB limit it
  reached 3.07 dB. Nothing gets louder. A comparison with the profile on and off can therefore be unfair in those cases.
- **The seed is reproducible on one .NET version.** .NET doesn't promise the same `Random` sequence in future versions.
  Save the profile, not the seed.

## Still to check with real listeners

The simulations check the arithmetic. They don't show that anybody hears an improvement. That needs people, on the
speakers and headphones they use:

- whether they prefer their profile to Flat when they don't know which is which, at matched volume;
- whether repeating the test another day, or with other music, gives a similar profile;
- whether they can hear differences this small, and how often they answer "No difference";
- whether 12 rounds is tiring, and whether the fixed values (step size, slip chance, odds of no taste, how fast votes are believed), which
  were chosen with simulations, suit real answers.
