# Several tracks on one device: new test families

Written by `tools/adaptive-model` (`tracks evaluate`). 120 synthetic sources from 10 families: brass, marimba, strummed guitar, voice over a beat, snare and synth, bowed strings, long kicks, offbeat bass, open hats, tambourine. Every row plays the same 200 sessions of 30 tracks of 30 s. A track counts as *on* if the cut was on for at least half of its audible seconds, and only tracks 11 to 30 count, when every detector has heard enough unless songs repeat or are silent. The host cuts 2 dB while a detector is on, and the detector hears the result.

## All detectors, mixed listening

80% balanced songs, 10% bass-heavy and 10% bright on purpose. On levels were set on the tuning families to allow the same false activations as the fixed rules there. *Candidate* did best in tuning.

| Detector | False: bass | False: highs | Bass +6 found | Bass +9 found | Highs +6 found | Highs +9 found |
| --- | --- | --- | --- | --- | --- | --- |
| Fixed rules | 17% (666 of 4000) | 0% (0 of 4000) | 53% (2131 of 4000) | 72% (2873 of 4000) | 11% (429 of 4000) | 16% (647 of 4000) |
| Re-tuned rules | 10% (399 of 4000) | 10% (392 of 4000) | 40% (1585 of 4000) | 58% (2317 of 4000) | 32% (1294 of 4000) | 58% (2303 of 4000) |
| Single-track TonePredictor | 10% (383 of 4000) | 13% (511 of 4000) | 34% (1357 of 4000) | 49% (1942 of 4000) | 55% (2195 of 4000) | 72% (2876 of 4000) |
| Rules, 3 tracks, median | 22% (882 of 4000) | 1% (57 of 4000) | 83% (3326 of 4000) | 99% (3980 of 4000) | 14% (557 of 4000) | 38% (1526 of 4000) |
| Rules, 5 tracks, median | 26% (1052 of 4000) | 1% (56 of 4000) | 93% (3730 of 4000) | 100% (4000 of 4000) | 40% (1580 of 4000) | 84% (3365 of 4000) |
| Rules, 5 tracks, trimmed mean | 29% (1146 of 4000) | 1% (43 of 4000) | 98% (3903 of 4000) | 100% (4000 of 4000) | 33% (1309 of 4000) | 75% (2991 of 4000) |
| Rules, 10 tracks, median | 32% (1274 of 4000) | 1% (28 of 4000) | 100% (3988 of 4000) | 100% (4000 of 4000) | 69% (2771 of 4000) | 99% (3964 of 4000) |
| Rules, 10 tracks, trimmed mean (**candidate**) | 35% (1407 of 4000) | 1% (52 of 4000) | 100% (3998 of 4000) | 100% (4000 of 4000) | 65% (2587 of 4000) | 98% (3910 of 4000) |
| Predictor, 3 tracks, median | 22% (877 of 4000) | 2% (80 of 4000) | 75% (2995 of 4000) | 96% (3852 of 4000) | 19% (751 of 4000) | 53% (2130 of 4000) |
| Predictor, 5 tracks, median | 24% (951 of 4000) | 4% (175 of 4000) | 87% (3468 of 4000) | 100% (3991 of 4000) | 74% (2950 of 4000) | 96% (3837 of 4000) |
| Predictor, 5 tracks, trimmed mean | 29% (1156 of 4000) | 4% (151 of 4000) | 94% (3748 of 4000) | 100% (4000 of 4000) | 65% (2601 of 4000) | 95% (3805 of 4000) |
| Predictor, 10 tracks, median | 31% (1232 of 4000) | 6% (256 of 4000) | 98% (3903 of 4000) | 99% (3956 of 4000) | 92% (3699 of 4000) | 96% (3823 of 4000) |
| Predictor, 10 tracks, trimmed mean | 37% (1462 of 4000) | 5% (219 of 4000) | 99% (3950 of 4000) | 99% (3956 of 4000) | 90% (3583 of 4000) | 96% (3833 of 4000) |
| Learned, 3 tracks, median | 16% (624 of 4000) | 1% (52 of 4000) | 73% (2925 of 4000) | 89% (3543 of 4000) | 18% (726 of 4000) | 60% (2397 of 4000) |
| Learned, 5 tracks, median | 18% (714 of 4000) | 3% (112 of 4000) | 85% (3387 of 4000) | 98% (3919 of 4000) | 74% (2946 of 4000) | 96% (3853 of 4000) |
| Learned, 5 tracks, trimmed mean | 21% (826 of 4000) | 2% (71 of 4000) | 90% (3589 of 4000) | 99% (3968 of 4000) | 65% (2586 of 4000) | 96% (3832 of 4000) |
| Learned, 10 tracks, median | 25% (985 of 4000) | 2% (92 of 4000) | 99% (3969 of 4000) | 100% (4000 of 4000) | 91% (3623 of 4000) | 99% (3976 of 4000) |
| Learned, 10 tracks, trimmed mean | 27% (1063 of 4000) | 1% (47 of 4000) | 100% (3983 of 4000) | 100% (4000 of 4000) | 86% (3457 of 4000) | 100% (3995 of 4000) |

## Uncertainty

95% intervals from 200 rounds that draw the families again with replacement and make 60 new sessions each. The differences compare both detectors in the same round. Recall is over +6 and +9 dB together.

| Detector | False: bass or highs | Bass recall | High recall | False, minus fixed rules | Bass recall, minus fixed rules | High recall, minus fixed rules |
| --- | --- | --- | --- | --- | --- | --- |
| Fixed rules | 17% (10% to 29%) | 63% (36% to 90%) | 13% (10% to 16%) | - | - | - |
| Re-tuned rules | 20% (15% to 22%) | 49% (22% to 81%) | 45% (21% to 65%) | +3 (-10 to +8) | -14 (-21 to -7) | +32 (+11 to +50) |
| Single-track TonePredictor | 22% (17% to 26%) | 41% (16% to 72%) | 63% (36% to 88%) | +6 (-8 to +12) | -21 (-32 to -10) | +50 (+24 to +73) |
| Rules, 10 tracks, trimmed mean | 36% (4% to 94%) | 100% (95% to 100%) | 81% (37% to 98%) | +20 (-8 to +66) | +37 (+10 to +58) | +68 (+27 to +84) |
| Learned, 10 tracks, trimmed mean | 28% (6% to 74%) | 100% (98% to 100%) | 93% (56% to 100%) | +11 (-5 to +49) | +37 (+10 to +64) | +80 (+44 to +88) |

## At the same false activation rate

For analysis only: here the on levels are moved **on these families** until each band has no more false activations than the fixed rules (16.7% bass, 0.0% highs). A real detector couldn't know these levels. Small overshoots come from setting one band at a time.

| Detector | False: bass | False: highs | Bass recall | High recall |
| --- | --- | --- | --- | --- |
| Fixed rules | 16.7% | 0.0% | 63% | 13% |
| Re-tuned rules | 16.7% | 0.2% | 63% | 16% |
| Single-track TonePredictor | 16.5% | 0.0% | 56% | 12% |
| Rules, 3 tracks, median | 16.4% | 0.1% | 87% | 7% |
| Rules, 5 tracks, median | 15.3% | 0.0% | 93% | 16% |
| Rules, 5 tracks, trimmed mean | 16.6% | 0.1% | 94% | 26% |
| Rules, 10 tracks, median | 16.5% | 0.0% | 98% | 60% |
| Rules, 10 tracks, trimmed mean | 16.6% | 0.0% | 99% | 63% |
| Predictor, 3 tracks, median | 14.9% | 0.1% | 77% | 2% |
| Predictor, 5 tracks, median | 15.9% | 0.0% | 89% | 18% |
| Predictor, 5 tracks, trimmed mean | 16.2% | 0.0% | 91% | 23% |
| Predictor, 10 tracks, median | 16.1% | 0.0% | 95% | 76% |
| Predictor, 10 tracks, trimmed mean | 16.5% | 0.0% | 97% | 65% |
| Learned, 3 tracks, median | 16.6% | 0.0% | 82% | 8% |
| Learned, 5 tracks, median | 16.7% | 0.1% | 90% | 34% |
| Learned, 5 tracks, trimmed mean | 16.6% | 0.0% | 93% | 34% |
| Learned, 10 tracks, median | 16.6% | 0.0% | 99% | 84% |
| Learned, 10 tracks, trimmed mean | 16.6% | 0.0% | 100% | 86% |

## Wrong band

Tracks with the cut on the band that did *not* have the fault, +6 and +9 dB together.

| Detector | Highs cut with a bass fault | Bass cut with a high fault |
| --- | --- | --- |
| Fixed rules | 0% (0 of 8000) | 11% (914 of 8000) |
| Re-tuned rules | 3% (220 of 8000) | 8% (634 of 8000) |
| Single-track TonePredictor | 8% (612 of 8000) | 9% (708 of 8000) |
| Rules, 10 tracks, trimmed mean | 0% (0 of 8000) | 13% (1022 of 8000) |
| Learned, 10 tracks, trimmed mean | 0% (0 of 8000) | 1% (65 of 8000) |

## By kind of listening

*False* is either band on a device without a fault. *Sessions* counts those with at least one such track. Recall is for +9 dB faults.

| Listening | Detector | False | Sessions with a false one | Bass +9 found | Highs +9 found |
| --- | --- | --- | --- | --- | --- |
| mixed | Fixed rules | 17% (666 of 4000) | 186 of 200 | 72% (2873 of 4000) | 16% (647 of 4000) |
| mixed | Re-tuned rules | 20% (791 of 4000) | 194 of 200 | 58% (2317 of 4000) | 58% (2303 of 4000) |
| mixed | Single-track TonePredictor | 22% (894 of 4000) | 197 of 200 | 49% (1942 of 4000) | 72% (2876 of 4000) |
| mixed | Rules, 10 tracks, trimmed mean | 36% (1459 of 4000) | 137 of 200 | 100% (4000 of 4000) | 98% (3910 of 4000) |
| mixed | Learned, 10 tracks, trimmed mean | 28% (1110 of 4000) | 122 of 200 | 100% (4000 of 4000) | 100% (3995 of 4000) |
| one family | Fixed rules | 12% (467 of 4000) | 67 of 200 | 66% (2641 of 4000) | 6% (226 of 4000) |
| one family | Re-tuned rules | 0% (0 of 4000) | 0 of 200 | 57% (2266 of 4000) | 55% (2207 of 4000) |
| one family | Single-track TonePredictor | 0% (0 of 4000) | 0 of 200 | 47% (1888 of 4000) | 65% (2598 of 4000) |
| one family | Rules, 10 tracks, trimmed mean | 34% (1340 of 4000) | 67 of 200 | 100% (3982 of 4000) | 66% (2640 of 4000) |
| one family | Learned, 10 tracks, trimmed mean | 31% (1227 of 4000) | 65 of 200 | 100% (3995 of 4000) | 66% (2640 of 4000) |
| change of family halfway | Fixed rules | 9% (378 of 4000) | 95 of 200 | 61% (2427 of 4000) | 6% (226 of 4000) |
| change of family halfway | Re-tuned rules | 0% (0 of 4000) | 0 of 200 | 50% (2014 of 4000) | 56% (2244 of 4000) |
| change of family halfway | Single-track TonePredictor | 0% (0 of 4000) | 0 of 200 | 42% (1700 of 4000) | 66% (2639 of 4000) |
| change of family halfway | Rules, 10 tracks, trimmed mean | 37% (1463 of 4000) | 111 of 200 | 100% (3981 of 4000) | 77% (3087 of 4000) |
| change of family halfway | Learned, 10 tracks, trimmed mean | 31% (1236 of 4000) | 107 of 200 | 100% (3994 of 4000) | 79% (3163 of 4000) |
| one song on repeat | Fixed rules | 12% (480 of 4000) | 24 of 200 | 52% (2060 of 4000) | 12% (500 of 4000) |
| one song on repeat | Re-tuned rules | 14% (540 of 4000) | 27 of 200 | 42% (1700 of 4000) | 50% (2000 of 4000) |
| one song on repeat | Single-track TonePredictor | 14% (540 of 4000) | 27 of 200 | 42% (1680 of 4000) | 57% (2300 of 4000) |
| one song on repeat | Rules, 10 tracks, trimmed mean | 0% (0 of 4000) | 0 of 200 | 0% (0 of 4000) | 0% (0 of 4000) |
| one song on repeat | Learned, 10 tracks, trimmed mean | 0% (0 of 4000) | 0 of 200 | 0% (0 of 4000) | 0% (0 of 4000) |
| four songs on repeat | Fixed rules | 17% (685 of 4000) | 93 of 200 | 74% (2960 of 4000) | 17% (665 of 4000) |
| four songs on repeat | Re-tuned rules | 20% (800 of 4000) | 105 of 200 | 61% (2440 of 4000) | 54% (2160 of 4000) |
| four songs on repeat | Single-track TonePredictor | 22% (870 of 4000) | 111 of 200 | 50% (2015 of 4000) | 74% (2970 of 4000) |
| four songs on repeat | Rules, 10 tracks, trimmed mean | 0% (0 of 4000) | 0 of 200 | 0% (0 of 4000) | 0% (0 of 4000) |
| four songs on repeat | Learned, 10 tracks, trimmed mean | 0% (0 of 4000) | 0 of 200 | 0% (0 of 4000) | 0% (0 of 4000) |
| quiet passages | Fixed rules | 11% (439 of 4000) | 175 of 200 | 50% (2018 of 4000) | 11% (426 of 4000) |
| quiet passages | Re-tuned rules | 13% (525 of 4000) | 190 of 200 | 33% (1306 of 4000) | 38% (1532 of 4000) |
| quiet passages | Single-track TonePredictor | 18% (730 of 4000) | 196 of 200 | 43% (1733 of 4000) | 67% (2670 of 4000) |
| quiet passages | Rules, 10 tracks, trimmed mean | 30% (1191 of 4000) | 116 of 200 | 100% (4000 of 4000) | 97% (3899 of 4000) |
| quiet passages | Learned, 10 tracks, trimmed mean | 22% (865 of 4000) | 109 of 200 | 100% (4000 of 4000) | 100% (3995 of 4000) |
| every third track silent | Fixed rules | 16% (404 of 2600) | 164 of 200 | 64% (1663 of 2600) | 13% (326 of 2600) |
| every third track silent | Re-tuned rules | 17% (431 of 2600) | 174 of 200 | 52% (1362 of 2600) | 51% (1327 of 2600) |
| every third track silent | Single-track TonePredictor | 18% (469 of 2600) | 181 of 200 | 48% (1245 of 2600) | 65% (1698 of 2600) |
| every third track silent | Rules, 10 tracks, trimmed mean | 23% (609 of 2600) | 92 of 200 | 77% (2000 of 2600) | 75% (1952 of 2600) |
| every third track silent | Learned, 10 tracks, trimmed mean | 19% (505 of 2600) | 82 of 200 | 77% (2000 of 2600) | 77% (1995 of 2600) |
| 70% bass-heavy on purpose | Fixed rules | 76% (3050 of 4000) | 200 of 200 | 93% (3734 of 4000) | 2% (83 of 4000) |
| 70% bass-heavy on purpose | Re-tuned rules | 70% (2788 of 4000) | 200 of 200 | 89% (3563 of 4000) | 23% (925 of 4000) |
| 70% bass-heavy on purpose | Single-track TonePredictor | 68% (2736 of 4000) | 200 of 200 | 78% (3110 of 4000) | 77% (3087 of 4000) |
| 70% bass-heavy on purpose | Rules, 10 tracks, trimmed mean | 100% (4000 of 4000) | 200 of 200 | 100% (4000 of 4000) | 28% (1130 of 4000) |
| 70% bass-heavy on purpose | Learned, 10 tracks, trimmed mean | 100% (4000 of 4000) | 200 of 200 | 100% (4000 of 4000) | 95% (3784 of 4000) |
| 70% bright on purpose | Fixed rules | 2% (77 of 4000) | 64 of 200 | 65% (2581 of 4000) | 73% (2924 of 4000) |
| 70% bright on purpose | Re-tuned rules | 67% (2683 of 4000) | 200 of 200 | 49% (1963 of 4000) | 89% (3565 of 4000) |
| 70% bright on purpose | Single-track TonePredictor | 74% (2943 of 4000) | 200 of 200 | 54% (2140 of 4000) | 54% (2173 of 4000) |
| 70% bright on purpose | Rules, 10 tracks, trimmed mean | 97% (3878 of 4000) | 200 of 200 | 100% (4000 of 4000) | 100% (4000 of 4000) |
| 70% bright on purpose | Learned, 10 tracks, trimmed mean | 98% (3917 of 4000) | 200 of 200 | 84% (3379 of 4000) | 100% (4000 of 4000) |

## Time to detect

Mixed listening, fault from the first second. Seconds are for these 30 s tracks. The last column is for songs of 3.5 minutes, and only makes sense for detectors that wait for whole tracks.

| Detector | Fault | Ever found | Median | 9 in 10 found within | Median with whole songs |
| --- | --- | --- | --- | --- | --- |
| Fixed rules | bass +6 dB | 200 of 200 | 33 s | 93 s | - |
| Fixed rules | bass +9 dB | 200 of 200 | 3 s | 63 s | - |
| Fixed rules | highs +6 dB | 194 of 200 | 183 s | 633 s | - |
| Fixed rules | highs +9 dB | 196 of 200 | 123 s | 393 s | - |
| Re-tuned rules | bass +6 dB | 200 of 200 | 33 s | 153 s | - |
| Re-tuned rules | bass +9 dB | 200 of 200 | 32 s | 93 s | - |
| Re-tuned rules | highs +6 dB | 200 of 200 | 63 s | 167 s | - |
| Re-tuned rules | highs +9 dB | 200 of 200 | 33 s | 93 s | - |
| Single-track TonePredictor | bass +6 dB | 200 of 200 | 36 s | 155 s | - |
| Single-track TonePredictor | bass +9 dB | 200 of 200 | 13 s | 94 s | - |
| Single-track TonePredictor | highs +6 dB | 200 of 200 | 35 s | 95 s | - |
| Single-track TonePredictor | highs +9 dB | 200 of 200 | 5 s | 64 s | - |
| Rules, 10 tracks, trimmed mean | bass +6 dB | 200 of 200 | 301 s | 301 s | 35 min |
| Rules, 10 tracks, trimmed mean | bass +9 dB | 200 of 200 | 301 s | 301 s | 35 min |
| Rules, 10 tracks, trimmed mean | highs +6 dB | 186 of 200 | 361 s | 811 s | 42 min |
| Rules, 10 tracks, trimmed mean | highs +9 dB | 200 of 200 | 301 s | 301 s | 35 min |
| Learned, 10 tracks, trimmed mean | bass +6 dB | 200 of 200 | 301 s | 301 s | 35 min |
| Learned, 10 tracks, trimmed mean | bass +9 dB | 200 of 200 | 301 s | 301 s | 35 min |
| Learned, 10 tracks, trimmed mean | highs +6 dB | 197 of 200 | 301 s | 511 s | 35 min |
| Learned, 10 tracks, trimmed mean | highs +9 dB | 200 of 200 | 301 s | 301 s | 35 min |

## Time to recover

A +9 dB fault goes away after track 12, or the listener moves to a second device without one. *Tracks to let go* counts the tracks from the change until the cut on that band is off for a whole track, among sessions where it was on at the change.

| Detector | Change | On at the change | Median tracks to let go | Never let go in 18 tracks |
| --- | --- | --- | --- | --- |
| Fixed rules | bass +9 dB, fault gone | 151 of 200 | 0 | 0 of 151 |
| Fixed rules | highs +9 dB, fault gone | 39 of 200 | 0 | 0 of 39 |
| Fixed rules | bass +9 dB, new device | 151 of 200 | 0 | 0 of 151 |
| Fixed rules | highs +9 dB, new device | 39 of 200 | 0 | 0 of 39 |
| Re-tuned rules | bass +9 dB, fault gone | 125 of 200 | 0 | 0 of 125 |
| Re-tuned rules | highs +9 dB, fault gone | 110 of 200 | 0 | 0 of 110 |
| Re-tuned rules | bass +9 dB, new device | 125 of 200 | 0 | 0 of 125 |
| Re-tuned rules | highs +9 dB, new device | 110 of 200 | 0 | 0 of 110 |
| Single-track TonePredictor | bass +9 dB, fault gone | 107 of 200 | 0 | 0 of 107 |
| Single-track TonePredictor | highs +9 dB, fault gone | 134 of 200 | 0 | 0 of 134 |
| Single-track TonePredictor | bass +9 dB, new device | 107 of 200 | 0 | 0 of 107 |
| Single-track TonePredictor | highs +9 dB, new device | 134 of 200 | 0 | 0 of 134 |
| Rules, 10 tracks, trimmed mean | bass +9 dB, fault gone | 200 of 200 | 14 | 64 of 200 |
| Rules, 10 tracks, trimmed mean | highs +9 dB, fault gone | 189 of 200 | 7 | 2 of 189 |
| Rules, 10 tracks, trimmed mean | bass +9 dB, new device | 200 of 200 | 0 | 0 of 200 |
| Rules, 10 tracks, trimmed mean | highs +9 dB, new device | 189 of 200 | 0 | 0 of 189 |
| Learned, 10 tracks, trimmed mean | bass +9 dB, fault gone | 200 of 200 | 10 | 18 of 200 |
| Learned, 10 tracks, trimmed mean | highs +9 dB, fault gone | 199 of 200 | 8 | 7 of 199 |
| Learned, 10 tracks, trimmed mean | bass +9 dB, new device | 200 of 200 | 0 | 0 of 200 |
| Learned, 10 tracks, trimmed mean | highs +9 dB, new device | 199 of 200 | 0 | 0 of 199 |

## The rule for adoption

Fixed before these families were run: the candidate must have no more false activations than the fixed rules in mixed listening and in every other kind of listening (2 points of tolerance there), no less recall in either band, and at least one recall gain whose interval stays above zero.

| Check for Rules, 10 tracks, trimmed mean | Result |
| --- | --- |
| False activations in mixed listening not worse | **fail** |
| False activations in the other kinds not worse (worse: one family, change of family halfway, quiet passages, every third track silent, 70% bass-heavy on purpose, 70% bright on purpose) | **fail** |
| Bass recall not worse | pass |
| High recall not worse | pass |
| A clear gain in some band | pass |

**No-go.**
