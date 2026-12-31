# Personal sound profile

`AutoEqualizer.Core.Personalization` turns 6 to 12 A/B choices into a gentle ten-band tone correction that can be added to
any preset. The preference session runs in memory. The app's playback controller can apply a saved profile for
the default Windows output. Open **Settings → My Sound → Calibrate** and choose a source.
**Your song** repeats four seconds of the playing song on both sides and goes on to the next four in each round. It asks the
player to jump back, so nothing is recorded; if the player can't, the song just goes on. **A built-in sample** repeats the
same locally synthesized four seconds in every round. No microphone, audio capture or external files are involved.

The [shared listening engine](playback.md#comparing-two-sounds) plays both sides, changes between them by itself and asks for
two seconds of each before a vote. The rounds never say which version is which. The result is a
[quick comparison](playback.md#quick-comparison) of Original and My Sound, with an optional Blind mode. Its vote isn't kept
and doesn't change the profile: only the votes of the rounds make it.

## Playback integration

`AutoEqController.RunCalibration` takes a synchronous callback that shows the modal window.
The Settings button uses this pattern.

```csharp
_controller.RunCalibration(session =>
{
    var window = new SoundDnaWindow(_state.Output.Name, session.Audition, session.Compare, session.Save,
        sample => _controller.Compare(needsMusic: true, sample),
        () => _state is { HasTrack: true, IsPlaying: true } ? (_state.TrackTitle, _state.Artist) : null)
        { Owner = this };
    session.OutputChanged += window.Close;
    try { window.ShowDialog(); }
    finally { session.OutputChanged -= window.Close; }
});
```

The host also calls `window.OnMusicChanged` when the song changes, pauses or goes on.

The controller suspends regular preset writes during the dialog and changes APO for each audition, with a song and with the
sample. A successful config write cannot verify live APO processing.
Original and My Sound use a snapshot of the base preset and boost at dialog entry. Original omits any personal
profile. My Sound adds the candidate at the chosen intensity. Only the louder side gets extra attenuation, estimated from
what was measured in the passage or the song if there is anything. See [loudness-matching.md](loudness-matching.md).
Closing restores the latest song's preset with the saved profile, even if the song changed during the dialog.

Profiles live in `sound-profiles/<endpoint GUID>.json` under the app data directory. A successful save
replaces only the selected output's file. A switch invalidates the old session before loading another profile.
APO's preset file is global. Device selection follows the Windows default, so simultaneous playback on
separately routed outputs does not have independent EQ. On normal exit the app restores the base preset.

## Optional learning from saved edits

After calibration, enable **Learn from saved presets** in Settings for each output you want to use.
The editor compares the saved bands to the starting preset. For a Sound Assistant draft the baseline
is the preset before the request. Only a successful preset save can contribute one observation.
Failed saves, previews, cancellations, renames and genre resets never count. Closing a suggestion
provides no evidence about which part you disliked. A device switch invalidates pending observations.

Each output keeps up to 12 recent edits per genre. After three consistent changes, the card
asks whether to share the preference. Ignoring or dismissing the card keeps the change local
to that genre. **All genres** shares the preference with other genres unless they have their
own conflicting preference. Settings lets you review, change or forget each choice.

These adjustments apply to the bands that are still as shipped, on factory presets, edited genres and presets made from them.
A band the user moved already has their change in it. The editor and Sound Assistant start from what is heard, with the learned
change included. On save, untouched bands go back to their value without it, because every output shares the presets.
Recalibration, profile removal and switching learning off preserve the separate history.
Bypassing My Sound or setting intensity to zero pauses both playback correction and learning.
**Forget all** clears learned preferences on the selected output.
If a profile can't be read, **Start over** keeps the file as a copy and lets you calibrate again.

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

1. **Ask.** Each block covers all three tones in shuffled order. The first block starts from flat.
   The next blocks center each question around the estimated preference, leaving room for both directions.
   Each tone starts at 12 dB. A or B narrows only that tone to 8, 5 and finally 3 dB.
   No difference ("Can’t tell" on screen) moves halfway back toward the last distinguishable contrast. The next
   choice bisects the interval again. For example, 12 → 8 → 10 → 9 follows a choice, a tie and a choice.
   Two initial ties at 12 retire that tone. Three votes in the same direction retire it if at least 80%
   of the posterior weight agrees. This threshold is a heuristic. Use IsComplete to stop and
   MaximumRounds for the shrinking upper bound. These are nominal peak separations before preamp compensation.
   For auditions only, bass uses weights 0.9, 1, 1, 0.5 at 31–250 Hz and treble uses 0.5, 1, 0.85
   at 4–16 kHz. The final profile uses the original shapes above. Previews allow ±6 dB and attenuate
   the louder side for matching. The saved correction stays within ±3 dB with a 2 dB neighbor limit.
2. **Learn.** Listeners whose taste is closer to the chosen version become more likely, the others less. Curves are
   compared with their estimated loudness taken out, because A and B play equally loud: what the listener hears is the
   balance between bands. A 5% chance of a slip is allowed for on each side, so no single vote rules anybody out.
3. **Adapt.** Subsequent blocks use the updated estimate. When every final offset is smaller than
   0.3 dB in magnitude the dialog flags a weak result and offers the usual Save and Discard actions.

**Thin evidence.** Because "no taste" starts out ahead, one vote barely moves the estimate, whichever round it falls in.
It takes several votes that agree to build a correction, and votes that contradict each other leave it near zero.

**No difference** counts as half a vote for each version. Until a tone gets a directional
answer, ties blend evidence from the specific tone with the full curve after subtracting the bias of
a flat listener. The likelihood scale grows with contrast so a wide probe cannot dominate a narrow
one simply because it is wider. If every directional choice also favors flat, the result stays flat.
A single choice cannot change the profile. The strongest evidence against flat (RMS distance difference)
scales the correction up to full strength at 0.2 dB. An isolated 0.1 dB offset is discarded.

**Position bias.** The seed decides the order of the questions and which version is A. Within each tone, the turned-up
version is A, B, B, A or the reverse, so always answering the same letter nearly cancels out.

**Loudness.** Pairs use the pre-amp of `EqPreset`, so A and B have the same estimated loudness. Gains are already in
tenths of a dB, so `ApoConfig.RenderPreset` only rounds the pre-amp. This is the app's estimate for typical music. While they
play, the louder one in the passage or the song that was measured is lowered too, which is much closer
([measurements](loudness-matching.md)). Neither is a LUFS measurement, and the pre-amp margin is not an absolute guarantee against clipping.

## Results with simulated listeners

Each listener has a hand-drawn target curve that is not a mix of the three tones above, and picks whichever version is
closer to it. Distance is the RMS difference over the ten bands after evening out the volume of both curves. Offsets
are for seed 1; "left" is the distance remaining compared with Flat, over 100 seeds. These three simulated targets took 10–11 rounds.

| Listener | 31 | 62 | 125 | 250 | 500 | 1k | 2k | 4k | 8k | 16k | Distance, Flat | Distance, profile | Left: average / worst |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Warm and dark | 1.9 | 1.9 | 1.3 | 0.6 | -0.1 | -0.3 | -0.4 | -0.8 | -1.1 | -1.5 | 1.60 dB | 0.47 dB | 29% / 34% |
| Lean and bright | -2.0 | -2.0 | -1.3 | -0.7 | 0.2 | 0.4 | 0.6 | 0.9 | 1.2 | 1.5 | 1.70 dB | 0.56 dB | 34% / 40% |
| Forward voices | -1.5 | -1.5 | -1.0 | -0.5 | 0.6 | 1.1 | 1.7 | 1.1 | 0.5 | -0.1 | 1.22 dB | 0.28 dB | 22% / 26% |

Other listeners have a taste in a single tone, and answer "No difference" when the two versions are within 0.05 dB RMS
of being equally close to it. Each row covers both directions and 100 seeds per direction:

| Taste | Bass, left on average | Presence | Treble | Sessions that ended farther than Flat |
|---|---|---|---|---|
| None | exactly zero | exactly zero | exactly zero | 0 of 100 |
| 0.2 dB | 99-100% | 96-100% | 97-100% | 0 of 600 |
| 0.5 dB | 55-59% | 35-38% | 34-38% | 0 of 600 |
| 1 dB | 36-39% | 26-28% | 19-23% | 0 of 600 |
| 2 dB | 32-33% | 25% | 15-16% | 0 of 600 |

- **Worst loudness difference within a pair:** under 0.0001 dB as calculated and 0.10 dB after rounding as in
  `RenderPreset`, over 200 seeds and seven ways of voting.
- **One stray vote among ties** leaves a neutral profile.
- **Contradictions:** a listener who reverses every second answer to each question gets a correction of 0.09 dB RMS on
  average, against 1.21 dB for a steady one.

To see these numbers again:

```
dotnet test tests/AutoEqualizer.Core.Tests -c Release --logger "console;verbosity=detailed"
```

## Known limits

- **Random answers still give some correction:** 0.46 dB RMS on average, against 1.21 dB for steady ones. Twelve votes
  aren't enough to tell a run of lucky guesses from a mild taste. The UI should let the user compare the result and
  discard it.
- **Small tastes and narrow ones are missed.** Three wide tones can't describe a single resonance, and strong tastes are
  underestimated on purpose.
- **Very faint tastes can end slightly farther than Flat.** Offsets are rounded to tenths of a dB.
- **Some combinations play quieter.** When a profile raises a band the preset already boosts, the preamp
  makes room for it first. Original/My Sound applies an extra cut to the louder side when necessary.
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
