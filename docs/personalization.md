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
half-dB steps. Mild tastes start out more likely than strong ones (this is a small Bayesian estimate).

1. **Ask.** The average listener is the current estimate. A pair is that estimate with one tone turned up in one
   version and down in the other. Each tone comes up four times.
2. **Learn.** Listeners whose taste is closer to the chosen version become more likely, the others less. A 5% chance
   of a slip is allowed for on each side, so no single vote rules anybody out.
3. **Adapt.** The next pair is built around the new estimate. The versions start 1.3 dB either side of it and close in
   to 1 dB as the votes agree.

For example, a listener who only cares about bass and always picks more of it is asked to compare these amounts at 31 Hz:
+1.3 or -1.3 dB, then +1.8 or -0.3, +2.2 or +0.2, and +2.5 or +0.5. One who picks more the first time and less the second
gets +1.3 or -0.7 as the third question: the estimate moved back.

**No difference** never adds a correction by itself. If both versions are equally far from neutral in that tone it
changes nothing; otherwise it counts as half a vote for the weaker one. Twelve ties give exactly ten zeros.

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
| Warm and dark | 1.8 | 1.8 | 1.2 | 0.6 | -0.2 | -0.4 | -0.6 | -0.9 | -1.3 | -1.6 | 1.60 dB | 0.45 dB | 29% / 30% |
| Lean and bright | -1.8 | -1.8 | -1.2 | -0.6 | 0.2 | 0.4 | 0.6 | 0.9 | 1.3 | 1.6 | 1.70 dB | 0.59 dB | 35% / 36% |
| Forward voices | -1.8 | -1.8 | -1.2 | -0.6 | 0.5 | 1.1 | 1.6 | 0.9 | 0.2 | -0.6 | 1.22 dB | 0.29 dB | 25% / 27% |

- **Worst loudness difference within a pair:** under 0.0001 dB as calculated and 0.10 dB after rounding as in
  `RenderPreset`, over 200 seeds and seven ways of voting (16,800 pairs).
- **Contradictions:** a listener who reverses every second answer to each question gets a correction of 0.26 dB RMS on
  average, against 1.19 dB for a steady one.

To see these numbers again:

```
dotnet test tests/AutoEqualizer.Core.Tests -c Release --logger "console;verbosity=detailed"
```

## Known limits

- **Random answers still give some correction:** 0.71 dB RMS on average, against 1.19 dB for steady ones. Twelve votes
  aren't enough to tell a guess from a mild taste. The UI should let the user compare the result and discard it.
- **Small tastes and narrow ones are missed.** Three wide tones can't describe a single resonance, and strong tastes are
  underestimated on purpose: the strongest offset learned in the tests was 1.8 dB.
- **Some combinations play quieter.** When a profile raises a band the preset already boosts, the pre-amp makes room for
  it first. With learned profiles at full intensity, 43 of 297 combinations with the shipped presets were more than
  0.2 dB quieter than the common loudness, and the worst was 2.03 dB (Electronic). With profiles at the ±3 dB limit it
  reached 3.07 dB. Nothing gets louder. A comparison with the profile on and off can therefore be unfair in those cases.
- **The seed is reproducible on one .NET version.** .NET doesn't promise the same `Random` sequence in future versions.
  Save the profile, not the seed.

## Still to check with real listeners

The simulations check the arithmetic. They don't show that anybody hears an improvement. That needs people, on the
speakers and headphones they use:

- whether they prefer their profile to Flat when they don't know which is which, at matched volume;
- whether repeating the test another day, or with other music, gives a similar profile;
- whether they can hear differences this small, and how often they answer "No difference";
- whether 12 rounds is tiring, and whether the fixed values (step sizes, slip chance, how fast votes are believed), which
  were chosen with simulations, suit real answers.
