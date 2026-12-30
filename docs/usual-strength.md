# Usual strength

Sound Assistant can start each suggestion at the strength the user usually picks for it, instead of at 100%. It changes no preset,
no calibration and no [learned preference](learned-preferences.md), and adds nothing that wasn't asked for.

It's off until the user turns it on, in **Settings → My Sound → Personalize Sound Assistant** or when Sound Assistant offers it, the
first time they move the intensity of something that could be learned. Saying no is remembered for every output.

## Rules

| What the user does | What it teaches |
|---|---|
| **Use for this session** | The intensity it had. Updating the session corrects that choice instead of adding one. |
| Prefers the sound they had in Blind mode and doesn't use the change | Half the intensity it had |
| Prefers the change in Blind mode, or can't tell | Nothing by itself |
| Closes without using it, **Edit as new preset** | Nothing. The preset editor has its own learning. |
| A moment ("dinner with friends"), several changes at once, a change for one song | Nothing. A moment isn't a taste, and with several changes the intensity can't be told apart. |
| Quick voice (Ctrl+Shift+F10) | Nothing, since nobody picks an intensity there. It does use what was learned. |
| My Sound's rounds and the blind tests | Nothing. They are kept apart. |

- **Kept by change, genre and output.** "A little more bass" says how much already, so it counts apart from "more bass".
- **After three choices** it starts at the middle one, rounded to 5% and never under 10%. One odd choice doesn't move it.
  The last twelve count.
- **It says so** under the intensity, with a button for full strength.
- **Several changes at once** start at the average of what is known about each. The rest count as 100%.
- **Other genres** start at 100% until the user picks **All genres** in Settings. One genre at a time speaks for all of them about each
  change, and a genre with its own three choices keeps its own.
- **Settings** also forgets one or all, with Undo. Switching it off keeps what was learned but doesn't use it.

## Code and storage

`UsualStrengths` (Core) has the rules and the file, `AssistantWindow.Usual.cs` the line and the offer, and `UsualSettings` the section
in Settings. Everything is in `usual-strengths.json`: the change, the genre and the percentage of each choice, by output GUID.
No words, songs or audio. If the file can't be read, nothing is used and it's left alone until the user presses **Start over**.

## Known limits

- Three choices, the middle one and "half" are careful guesses, not measurements with listeners.
- Who guesses in Blind mode picks the old sound half of the time, and that counts as one choice.
- A start that nobody moves counts as chosen again, so an early habit takes a few different choices to change.
