# Learned preferences

When someone keeps making the same change to a genre's preset, the app can keep it for that genre and ask, once, whether it
should apply to all genres. This page covers the core logic, which nothing in the app calls yet, and mockups of the
interface, which isn't built.

It replaces guessing. The [comparison in PR 17](https://github.com/gonzalozunino/auto-equalizer/pull/17) showed that the same saved
edits can come from someone who wants more bass everywhere and from someone who wants it only in Rock. That estimator isn't used
here.

## What the user sees

| | |
|---|---|
| ![A slim card at the bottom of the window asks: You often raise the bass in Rock](learned-preferences/1-question.png) | ![The card is replaced by a line of text with Undo](learned-preferences/2-answered.png) |
| **The question.** It takes the place of the status line after a save. It isn't a window, doesn't take the focus and blocks nothing. | **The answer**, with Undo, like changing a genre today. |
| ![The question for Jazz says that All genres would replace the extra bass from Rock](learned-preferences/3-conflict.png) | ![Settings lists each preference with Only this genre or All genres, and a button to forget it](learned-preferences/4-settings.png) |
| **Another genre disagrees.** The question says what would be replaced. | **Settings** lists everything learned on this output. |
| ![Learning switched off](learned-preferences/5-learning-off.png) | |
| **Switched off.** Nothing is used, added or asked, and nothing is lost. | |

There is no question in the overlay, at startup, or about a genre other than the one just saved. An unanswered question can be
answered in Settings, or the next time that genre is saved.

## Rules

- **Detecting.** Per band, at least three saves of the same genre must agree after subtracting those that disagree. The
  arithmetic is the one already used by "learn from saved presets": saves are capped at 2 dB, volume changes and anything under
  0.5 dB are ignored, and the result is at most 1 dB. Each genre keeps its last 12 edits.
- **Asking.** Bass (31 to 125 Hz), mids (250 Hz to 2 kHz) and treble (4 to 16 kHz) are asked about separately, so an answer
  about the bass says nothing about the treble. If several are open, one question covers them.
- **Until there is an answer**, it applies to that genre only. "Only Rock" keeps it that way.
- **"All genres"** applies the change as it was when answered. A genre with a learned change of its own in that part of the EQ
  keeps its own. They are never added up.
- **Conflicts.** Only one genre at a time can speak for all genres in each part of the EQ. A later "All genres" wins, and
  the earlier one goes back to its own genre.
- **Changing one's mind.** Once a genre's saves lean the other way, it is asked about again. If the earlier answer was "All genres", it
  stays until there is a new one, and either new answer ends it. The question should say so (`Replaces` is the same genre).
- **Dismissing** closes the question for good, unless the preference turns around. It keeps applying to its genre and can be changed in
  Settings.
- **Undo** takes back the last answer, dismissal or removal, until something else changes or the output does.
- **Presets with no genre** teach nothing, since there is no genre to ask about.

## Storage and existing data

Each output has its own file, `learned-preferences/<endpoint GUID>.json`, with the edits (genre and dB per band), answers and dismissals.
No song, preset name or audio. Sound DNA's calibration stays in `sound-profiles/`, which this code reads once and **never writes**. Calibrating again
doesn't erase what was learned, and forgetting it doesn't touch the calibration.

| Before | After |
|---|---|
| Learning on, with history | On. The edits count as evidence, so there may be a question, but nothing applies to all genres until it's answered. |
| Learning off, with history | Off. The edits are kept in case it is switched on. |
| Profile without learning, or no profile | Off |
| Learning data that is invalid | Off and empty, as before |

Nothing is written until the first change. From then on only the new file counts. Edits without a genre aren't carried over.
Today's rule applies one genre's edits to all of them; that stops for people who had it on, until they say "All genres".

If the new file is damaged or comes from a newer version, nothing is learned or applied and the file is left alone, unless the user
chooses to forget everything.

## Connecting it

```csharp
var learned = new LearnedPreferences(Path.Combine(appData, "learned-preferences"), Path.Combine(appData, "sound-profiles"));
learned.Select(endpointId);                       // On start and on every output change. null if there isn't one.

// After a genre's preset was saved. outputAtStart and before are from when editing began.
learned.Record(outputAtStart, genre, before, after, out var question);
if (question is not null) ShowCard(question.Text, question.Replaces);
learned.Answer(question, LearningScope.AllGenres);  // or ThisGenre, or learned.Dismiss(question)

// Playing an unedited factory preset. Never save this profile as a calibration.
SoundProfile profile = learned.Apply(calibration, genre);
```

- Remove the old automatic learning (`SavedPreference.Estimate`) in the same change, or both would apply.
- Pass only factory presets that the user hasn't edited. An edited one already contains their changes. So in practice what they
  hear is mostly "All genres" reaching the genres they haven't edited.
- Bypassing Sound DNA or setting its intensity to zero is up to the caller: don't call `Record` or `Apply` then.
- An answer to a question from another output, or one that is out of date, returns `false` and changes nothing.

## Known limits

- The three-save threshold and the amounts are careful guesses, not measurements with listeners.
- Saves are assumed to be independent. Raising the bass by 1 dB three times in a row counts the same as wanting +1 dB three times.
- "All genres" keeps the size it had when answered, even if later edits in that genre are bigger.

## Tests

```
dotnet test tests/AutoEqualizer.Core.Tests -c Release --filter "FullyQualifiedName~LearnedPreferencesTests"
```
