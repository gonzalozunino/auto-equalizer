# My Sound window tests

`tests/AutoEqualizer.SoundDna.Tests` shows the real `SoundDnaWindow`, presses its real controls and checks two things:
what the window shows, and what it asks its host to do. It reads no private fields. It also covers the card and the Settings
section of [learned preferences](learned-preferences.md).

## Run

On Windows, with the .NET 10 SDK and a signed-in desktop:

```
dotnet test tests/AutoEqualizer.SoundDna.Tests -c Release
```

Windows open and close by themselves for about a minute. Leave the keyboard and mouse alone meanwhile. Elsewhere,
`dotnet build` works but WPF can't run.

The workflow `sound-dna-ui.yml` runs the suite three times on `windows-latest` for pull requests and pushes to main
that touch `src/` or these tests. All runs must pass; nothing is retried. Started by hand from the Actions tab, it takes
another number of runs. The project isn't in `AutoEqualizer.sln`, so it must be named in the command.

## How it works

- `WpfThread`: one STA thread with a running Dispatcher and a plain `Application` with the app's theme. The app's own
  `App` is never created, so Equalizer APO, devices, audio and Spotify are out of reach.
- `TestDialog`: opens the window with `ShowDialog` and a fake host that records each callback in order. A test sets
  the fake's answers, moves the comparison's clock with `Wait`, and can close the window or keep the host busy inside a callback.
- `LearningHost`: a window with the learning card and Settings section, on the real learning code in a temporary folder.
- Clicks go through UI Automation. `Queue` piles them up like a double click, `Click` also waits until the window is idle.
- Keys go through WPF's input processing. Slider drags are the thumb's own drag events.
- `TestDialog.Show` ends each test by closing the window, waiting 350 ms and checking that the host got no late call.
- A test that takes over 30 s fails and its windows are closed. An exception nobody handled on the UI thread also fails it.

## What is covered

| File | Behavior |
| --- | --- |
| `ComparisonPlayerTests` | The same four seconds on both sides, changing by itself or by hand, two seconds of each, players that can't jump, pauses and new songs |
| `BlindTestTests` | A round for a song and for headphones, the hidden pick, song and output changes, the result, easing by itself and its Undo, failed saves |
| `EditorCompareTests` | Saved and Your changes at the same loudness, moving bands meanwhile, one blind vote, nothing left to compare, saving, cancelling, output changes, calls, silence, window sizes |
| `AssistantTests` | Words and voice, Before and After taking turns, Blind mode with one vote, another intensity, silence, the microphone during a comparison, the usual intensity and its offer |
| `RoundTests` | The song or the sample, 12 rounds, votes locked until two seconds of each version, the music pausing, failed audition and retry, double clicks, clicks while the host is busy |
| `ResultTests` | Neutral and non-neutral profiles, Original and My Sound, Blind mode with one vote, failed preview and retry, slider limit of ten previews a second and its final value |
| `SaveTests` | Saving right after dragging, After failing at 81%, save errors that outlive previews, retries, double clicks |
| `ClosingTests` | Cancel, Discard, Esc, X and the system close at each step, and closing inside every callback |
| `KeyboardAndLayoutTests` | The whole flow with the keyboard, holding Enter, a long output name in the smallest window |
| `LearningCardTests` | Every answer and its Undo, no focus taken, keyboard, held Enter, failed saves, use beside the intensity slider and Before/After |
| `LearningSettingsTests` | Amounts, scope, forgetting, switching off, damaged data, no output, failed saves |
| `UsualSettingsTests` | "Personalize Sound Assistant" in the real Settings: scope, forgetting, Undo, outputs, damaged data, failed saves |
| `WhyTests` | The song opens and closes the view, lines one by one, the chosen line kept when the genre changes, Settings and the editor taking its place, reasons, three window sizes |

Both also check that nothing is cut or overlaps at three widths, laid out for 100%, 125% and 150% scaling.

## Limits

- The host is fake. Real playback, device changes and storage belong to the app's integration tests.
- Clicks, keys and drags are made inside the process. Mouse hit testing and the Windows keyboard path aren't tested.
- Colors, animations, a screen that really has another scaling, high contrast and what a screen reader says aren't checked.
- The window picks its own random order of questions, so the order differs between runs. The checks hold for any order.
