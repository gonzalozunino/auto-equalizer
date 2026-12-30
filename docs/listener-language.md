# Listener language in Sound Assistant

The assistant interprets English descriptions of a listening problem or a desired change.
It embeds local examples and uses direction checks to select a bounded ten-band curve.
The examples are original paraphrases. No posts, user histories or trained weights from the
research projects are distributed with this vocabulary.

## Evidence and design choices

- [SocialFX](https://pseeth.github.io/public/papers/zheng_seetharaman_pardo_acmmm.pdf)
  studied how people describe different audio effects. Words such as bright, dark, warm,
  tinny and bassy are useful EQ clues. A generic preference such as "make it normal" needs clarification.
- [Pardo et al. on nontechnical audio controls](https://pseeth.github.io/public/papers/pardo_cartwright_seetharaman_kim_arts19.pdf)
  describe learning associations between words and settings through listening.
  Keep the preview and intensity control available because people can disagree on the strength.
- [Semantic Music Production meta-study](https://aes.org/publications/elibrary-page/?id=21823)
  compares SAFE, SocialFX and mix evaluations. These sources cover different listener groups and
  tasks. They do not validate the specific AutoEqualizer curves.

## Examples from listener discussions

| Listening problem | Interpretation used in the app |
| --- | --- |
| [Bass obscures the singer](https://www.reddit.com/r/headphones/comments/edumdn) | Reduce the masking bass. Reverse the source order and the direction may change. |
| [Sharp S sounds](https://www.reddit.com/r/HeadphoneAdvice/comments/1eo4jdi) | Suggest softer highs. This is a static EQ adjustment and cannot isolate consonants. |
| [Instruments blend together](https://www.reddit.com/r/HeadphoneAdvice/comments/oniggh) | Try a low-mid cut for muddiness. EQ cannot separate instruments. |
| [Underwater sound after plugging in headphones](https://www.reddit.com/r/techsupport/comments/m19fr5) | Ask the listener to check the connection before changing EQ. |

Forum posts illustrate language, not diagnoses or validated gain settings. The author of a
post may have audio expertise. Requests for a physical sensation such as feeling a kick drum
map to a bass suggestion with no guarantee the playback device can deliver that sensation.

## Reproducing the checks

Run `dotnet test tests/AutoEqualizer.Core.Tests -c Release --filter FullyQualifiedName~ListenerLanguageTests`.
The first 40 cases guided development. A second manually written set of 16 cases initially
matched 14 expected outcomes including four intentional rejections. Distant singing and
piercing treble were rejected. After adding related prototypes, both became regression cases.
The suite also checks connection feedback. This measures routing against developer expectations,
not listener satisfaction or accuracy on unseen users. Evaluate future changes with fresh
phrases and record wrong-direction suggestions separately from requests to rephrase.

## Trained fallback

The [local classifier](../tools/ListenerTraining/README.md) supplements the example index.
Its training set, evaluation prompts, first results and later replays are kept separately.
The shipped app includes only the trained projection and the existing encoder.

## Questions about the song

“Why does this sound boomy?” isn't a request for a change, so it's recognized before the examples.
[Playback](playback.md#asking-about-a-song) explains the answer. `SongQuestionTests` has the wordings checked, including those that must be refused.

## Moments

People also describe what they are doing instead of the sound. [Playback](playback.md#sound-assistant) lists the four
moments and their changes. `MomentTests` has the expressions checked, including the ones that must be refused.

## Combining changes

The assistant splits explicit separators first. For adjacent requests such as
“more bassy cleaner vocals”, it looks for a complete sequence of ordered known
phrases before asking the single-intent classifier. Strength words stay with the
following request. Opposing changes return a clarification. The same curve composer
handles both implicit and explicit boundaries and caps the combined offset at ±2 dB.

Run `dotnet test tests/AutoEqualizer.Core.Tests -c Release --filter FullyQualifiedName~CompoundRequestTests`
to compare 744 ordered pairs and 800 triples with their comma-separated equivalents.
These are constructed compatibility checks over known expressions, not a measure of
general language accuracy. The tests also cover partial requests, unsupported additions,
common typos and conflicts.
