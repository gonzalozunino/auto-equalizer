# Learned preferences

When someone keeps making the same change to a genre's preset, the app can keep it for that genre and ask, once, whether it
should apply to all genres. This page covers the logic and the two WPF controls that show it. **Nothing in the app uses them
yet**: see [Connecting it](#connecting-it).

It replaces guessing. The [comparison in PR 17](https://github.com/gonzalozunino/auto-equalizer/pull/17) showed that the same saved
edits can come from someone who wants more bass everywhere and from someone who wants it only in Rock. That estimator isn't used
here.

## What the user sees

These are the real controls on Windows, placed in the app's window by a temporary program. The app itself doesn't show them yet.

| | |
|---|---|
| ![A card at the bottom of the window: You seem to enjoy more bass in Rock. Apply it to other genres too?](learned-preferences/question.png) | ![The card is replaced by a line of text with Undo](learned-preferences/answered.png) |
| **The question.** It takes the place of the status line after a save. It isn't a window, doesn't take the focus and blocks nothing. | **The answer**, with Undo, like changing a genre today. |
| ![Your other genres get more bass, learned from Rock. Apply this instead?](learned-preferences/question-conflict.png) | ![Settings lists each preference with its amount, its genre, where it applies, and a button to forget it](learned-preferences/settings.png) |
| **Another genre disagrees.** The question says what would be replaced. | **Settings** lists everything learned on this output. The amount is that of the band that moves most. |
| ![Learning switched off](learned-preferences/settings-off.png) | ![The card below the intensity slider and the Before and After buttons](learned-preferences/with-intensity.png) |
| **Switched off.** Nothing is used, added or asked, and nothing is lost. | **Beside the intensity and the comparison** of the listening test, which keep working. |

Every other state:
[with the keyboard](learned-preferences/question-keyboard.png),
[two tones](learned-preferences/question-two-tones.png),
[a change of mind](learned-preferences/question-changed-mind.png),
[an answer that couldn't be saved](learned-preferences/question-not-saved.png),
[dismissed](learned-preferences/dismissed.png),
[one forgotten](learned-preferences/settings-forgot.png),
[nothing learned](learned-preferences/settings-empty.png),
[unreadable data](learned-preferences/settings-unreadable.png),
[no output](learned-preferences/settings-no-output.png),
[Settings and a question](learned-preferences/settings-and-question.png).
Sizes: 680×640 ([question](learned-preferences/small-question.png), [Settings](learned-preferences/small-settings.png)),
125% ([question](learned-preferences/scale-125-question.png), [Settings](learned-preferences/scale-125-settings.png)),
150% ([question](learned-preferences/scale-150-question.png), [Settings](learned-preferences/scale-150-settings.png)),
[480×480 at 150% with the comparison](learned-preferences/with-intensity-small-150.png).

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
  stays until there is a new one, and either new answer ends it. The question says so.
- **Dismissing** closes the question for good, unless the preference turns around. It keeps applying to its genre and can be changed in
  Settings.
- **Changing the scope in Settings** keeps the amount shown there, which may have grown since the question was answered.
- **Forgetting** removes one preference: its answer and its edits. If the genre also has the opposite one, that one stays as it is.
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

| | |
|---|---|
| `LearnedPreferences` (Core) | What is learned, stored and applied to a sound profile. |
| `LearningModel` (Core) | What the controls show and what their buttons do. One for the whole app. |
| `LearningCard` (WPF) | The question, then what happened, with Undo. Takes no room when there is nothing to say. |
| `LearningSettings` (WPF) | The Settings section. It grows with its content, so it goes where Settings already scrolls. |

The controls need only their `Model`. They never touch playback, and all the calls are made on the UI thread.

```csharp
var learned = new LearnedPreferences(Path.Combine(appData, "learned-preferences"), Path.Combine(appData, "sound-profiles"));
var model = new LearningModel(learned);
Card.Model = LearningSection.Model = model;

model.Select(endpointId, outputName);             // On start and on every output change. null if there isn't one.
model.PresetSaved(outputAtStart, genre, before, after); // After a save. The first and third are from when editing began.
model.Hide();                                     // Another song started: the card goes, the question stays open.
model.SoundChanged += (_, _) => ApplyCurrentSound(); // An answer, Undo or a switch can change what should play.

// Playing an unedited factory preset. Never save this profile as a calibration.
SoundProfile profile = learned.Apply(calibration, genre);
```

```xml
xmlns:learning="clr-namespace:AutoEqualizer.SoundDna.Learning"

<!-- MainWindow: a new Auto row under Body, not inside it. -->
<learning:LearningCard x:Name="Card" Grid.Row="2" Margin="20,0,20,16" />

<!-- In SettingsScroll, followed by a separator like the others. -->
<learning:LearningSettings x:Name="LearningSection" Margin="0,10,0,0" />
```

- **Keep the card out of `Body`.** Body's last row is already pushed out of view when the window is small or the Equalizer APO
  notice shows. In a row of its own the card stays in view and Body gives up the room.
- Call `UpdateSettingsHeight` when `Body` changes size, so Settings shrinks when the card appears.
- Hide the status line while the card is visible, and give the card Body's `LayoutTransform`, which follows Windows' text size.
- Remove the old automatic learning (`SavedPreference.Estimate`) in the same change, or both would apply.
- Pass only factory presets that the user hasn't edited to `Apply`. An edited one already contains their changes. So in practice
  what they hear is mostly "All genres" reaching the genres they haven't edited.
- Bypassing Sound DNA or setting its intensity to zero is up to the caller: don't call `PresetSaved` or `Apply` then.
- An answer to a question from another output, or one that is out of date, changes nothing.

## Known limits

- The three-save threshold and the amounts are careful guesses, not measurements with listeners.
- Saves are assumed to be independent. Raising the bass by 1 dB three times in a row counts the same as wanting +1 dB three times.
- "All genres" keeps the size it had when answered, even if later edits in that genre are bigger.

- The controls were checked for names, keyboard use and focus, but not with a real screen reader or in high contrast.

## Tests

The controls' tests need Windows: see [Sound DNA window tests](sound-dna-ui-tests.md). The rest run anywhere:

```
dotnet test tests/AutoEqualizer.Core.Tests -c Release --filter "FullyQualifiedName~Learn"
```
