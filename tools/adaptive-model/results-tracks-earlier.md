# Several tracks on one device: earlier test families

Written by `tools/adaptive-model` (`tracks evaluate`). 84 synthetic sources from 7 families: waltz, FM keys, drone and shaker, dialogue, hits, bass solo, cymbals. Every row plays the same 200 sessions of 30 tracks of 30 s. A track counts as *on* if the cut was on for at least half of its audible seconds, and only tracks 11 to 30 count, when every detector has heard enough unless songs repeat or are silent. The host cuts 2 dB while a detector is on, and the detector hears the result.

## All detectors, mixed listening

80% balanced songs, 10% bass-heavy and 10% bright on purpose. On levels were set on the tuning families to allow the same false activations as the fixed rules there. *Candidate* did best in tuning.

| Detector | False: bass | False: highs | Bass +6 found | Bass +9 found | Highs +6 found | Highs +9 found |
| --- | --- | --- | --- | --- | --- | --- |
| Fixed rules | 15% (589 of 4000) | 3% (115 of 4000) | 58% (2317 of 4000) | 78% (3121 of 4000) | 14% (573 of 4000) | 19% (758 of 4000) |
| Re-tuned rules | 10% (386 of 4000) | 21% (833 of 4000) | 34% (1352 of 4000) | 66% (2635 of 4000) | 46% (1849 of 4000) | 65% (2609 of 4000) |
| Single-track TonePredictor | 9% (349 of 4000) | 25% (1018 of 4000) | 25% (985 of 4000) | 47% (1872 of 4000) | 42% (1694 of 4000) | 63% (2521 of 4000) |
| Rules, 3 tracks, median | 18% (704 of 4000) | 5% (196 of 4000) | 87% (3469 of 4000) | 91% (3646 of 4000) | 28% (1112 of 4000) | 55% (2209 of 4000) |
| Rules, 5 tracks, median | 17% (683 of 4000) | 13% (538 of 4000) | 92% (3674 of 4000) | 96% (3823 of 4000) | 60% (2390 of 4000) | 84% (3355 of 4000) |
| Rules, 5 tracks, trimmed mean | 18% (722 of 4000) | 10% (406 of 4000) | 88% (3535 of 4000) | 96% (3841 of 4000) | 50% (2005 of 4000) | 82% (3266 of 4000) |
| Rules, 10 tracks, median | 17% (669 of 4000) | 16% (653 of 4000) | 98% (3911 of 4000) | 99% (3970 of 4000) | 83% (3305 of 4000) | 98% (3904 of 4000) |
| Rules, 10 tracks, trimmed mean (**candidate**) | 21% (826 of 4000) | 14% (553 of 4000) | 98% (3910 of 4000) | 100% (3989 of 4000) | 83% (3311 of 4000) | 98% (3923 of 4000) |
| Predictor, 3 tracks, median | 15% (604 of 4000) | 10% (382 of 4000) | 76% (3049 of 4000) | 88% (3535 of 4000) | 18% (723 of 4000) | 40% (1616 of 4000) |
| Predictor, 5 tracks, median | 13% (530 of 4000) | 15% (597 of 4000) | 89% (3542 of 4000) | 93% (3733 of 4000) | 58% (2323 of 4000) | 88% (3539 of 4000) |
| Predictor, 5 tracks, trimmed mean | 17% (697 of 4000) | 15% (619 of 4000) | 81% (3228 of 4000) | 90% (3618 of 4000) | 52% (2079 of 4000) | 85% (3405 of 4000) |
| Predictor, 10 tracks, median | 14% (561 of 4000) | 18% (716 of 4000) | 94% (3777 of 4000) | 95% (3801 of 4000) | 83% (3324 of 4000) | 93% (3703 of 4000) |
| Predictor, 10 tracks, trimmed mean | 17% (699 of 4000) | 17% (692 of 4000) | 92% (3699 of 4000) | 95% (3787 of 4000) | 81% (3237 of 4000) | 93% (3710 of 4000) |
| Learned, 3 tracks, median | 18% (738 of 4000) | 6% (239 of 4000) | 60% (2390 of 4000) | 74% (2954 of 4000) | 26% (1051 of 4000) | 58% (2330 of 4000) |
| Learned, 5 tracks, median | 19% (762 of 4000) | 16% (645 of 4000) | 73% (2929 of 4000) | 88% (3512 of 4000) | 69% (2776 of 4000) | 91% (3625 of 4000) |
| Learned, 5 tracks, trimmed mean | 19% (752 of 4000) | 12% (480 of 4000) | 74% (2965 of 4000) | 90% (3618 of 4000) | 63% (2533 of 4000) | 90% (3586 of 4000) |
| Learned, 10 tracks, median | 20% (780 of 4000) | 15% (582 of 4000) | 95% (3791 of 4000) | 99% (3961 of 4000) | 87% (3486 of 4000) | 99% (3971 of 4000) |
| Learned, 10 tracks, trimmed mean | 20% (791 of 4000) | 12% (471 of 4000) | 93% (3726 of 4000) | 99% (3975 of 4000) | 87% (3464 of 4000) | 99% (3964 of 4000) |

## Uncertainty

95% intervals from 200 rounds that draw the families again with replacement and make 60 new sessions each. The differences compare both detectors in the same round. Recall is over +6 and +9 dB together.

| Detector | False: bass or highs | Bass recall | High recall | False, minus fixed rules | Bass recall, minus fixed rules | High recall, minus fixed rules |
| --- | --- | --- | --- | --- | --- | --- |
| Fixed rules | 18% (12% to 29%) | 68% (33% to 92%) | 17% (9% to 34%) | - | - | - |
| Re-tuned rules | 30% (19% to 58%) | 50% (24% to 78%) | 56% (24% to 82%) | +13 (-3 to +44) | -18 (-27 to -9) | +39 (+14 to +60) |
| Single-track TonePredictor | 34% (17% to 65%) | 36% (15% to 62%) | 53% (27% to 77%) | +17 (-5 to +51) | -32 (-52 to -17) | +36 (+17 to +53) |
| Rules, 10 tracks, trimmed mean | 34% (10% to 95%) | 99% (48% to 100%) | 90% (40% to 100%) | +16 (-6 to +72) | +31 (+7 to +39) | +74 (+29 to +84) |
| Learned, 10 tracks, trimmed mean | 32% (10% to 88%) | 96% (47% to 100%) | 93% (54% to 100%) | +14 (-5 to +65) | +28 (+6 to +37) | +76 (+43 to +86) |

## At the same false activation rate

For analysis only: here the on levels are moved **on these families** until each band has no more false activations than the fixed rules (14.7% bass, 2.9% highs). A real detector couldn't know these levels. Small overshoots come from setting one band at a time.

| Detector | False: bass | False: highs | Bass recall | High recall |
| --- | --- | --- | --- | --- |
| Fixed rules | 14.7% | 2.9% | 68% | 17% |
| Re-tuned rules | 14.7% | 3.0% | 69% | 17% |
| Single-track TonePredictor | 14.5% | 2.1% | 64% | 9% |
| Rules, 3 tracks, median | 14.8% | 2.9% | 89% | 32% |
| Rules, 5 tracks, median | 14.0% | 2.6% | 93% | 46% |
| Rules, 5 tracks, trimmed mean | 14.7% | 2.9% | 91% | 46% |
| Rules, 10 tracks, median | 14.6% | 3.0% | 99% | 64% |
| Rules, 10 tracks, trimmed mean | 14.5% | 2.9% | 98% | 69% |
| Predictor, 3 tracks, median | 13.7% | 2.6% | 82% | 18% |
| Predictor, 5 tracks, median | 13.3% | 2.9% | 92% | 22% |
| Predictor, 5 tracks, trimmed mean | 14.6% | 2.9% | 84% | 27% |
| Predictor, 10 tracks, median | 14.1% | 3.1% | 95% | 24% |
| Predictor, 10 tracks, trimmed mean | 14.6% | 2.8% | 93% | 54% |
| Learned, 3 tracks, median | 15.1% | 3.0% | 65% | 32% |
| Learned, 5 tracks, median | 15.1% | 2.9% | 78% | 44% |
| Learned, 5 tracks, trimmed mean | 14.8% | 2.9% | 80% | 50% |
| Learned, 10 tracks, median | 14.9% | 2.9% | 96% | 58% |
| Learned, 10 tracks, trimmed mean | 15.1% | 2.8% | 95% | 73% |

## Wrong band

Tracks with the cut on the band that did *not* have the fault, +6 and +9 dB together.

| Detector | Highs cut with a bass fault | Bass cut with a high fault |
| --- | --- | --- |
| Fixed rules | 0% (20 of 8000) | 11% (886 of 8000) |
| Re-tuned rules | 6% (443 of 8000) | 9% (706 of 8000) |
| Single-track TonePredictor | 15% (1221 of 8000) | 8% (631 of 8000) |
| Rules, 10 tracks, trimmed mean | 1% (41 of 8000) | 8% (602 of 8000) |
| Learned, 10 tracks, trimmed mean | 1% (47 of 8000) | 1% (91 of 8000) |

## By kind of listening

*False* is either band on a device without a fault. *Sessions* counts those with at least one such track. Recall is for +9 dB faults.

| Listening | Detector | False | Sessions with a false one | Bass +9 found | Highs +9 found |
| --- | --- | --- | --- | --- | --- |
| mixed | Fixed rules | 18% (704 of 4000) | 193 of 200 | 78% (3121 of 4000) | 19% (758 of 4000) |
| mixed | Re-tuned rules | 30% (1219 of 4000) | 200 of 200 | 66% (2635 of 4000) | 65% (2609 of 4000) |
| mixed | Single-track TonePredictor | 34% (1367 of 4000) | 200 of 200 | 47% (1872 of 4000) | 63% (2521 of 4000) |
| mixed | Rules, 10 tracks, trimmed mean | 34% (1359 of 4000) | 138 of 200 | 100% (3989 of 4000) | 98% (3923 of 4000) |
| mixed | Learned, 10 tracks, trimmed mean | 32% (1261 of 4000) | 146 of 200 | 99% (3975 of 4000) | 99% (3964 of 4000) |
| one family | Fixed rules | 6% (251 of 4000) | 40 of 200 | 80% (3180 of 4000) | 13% (520 of 4000) |
| one family | Re-tuned rules | 15% (620 of 4000) | 31 of 200 | 71% (2852 of 4000) | 60% (2395 of 4000) |
| one family | Single-track TonePredictor | 15% (620 of 4000) | 31 of 200 | 51% (2025 of 4000) | 70% (2806 of 4000) |
| one family | Rules, 10 tracks, trimmed mean | 46% (1846 of 4000) | 99 of 200 | 79% (3175 of 4000) | 73% (2929 of 4000) |
| one family | Learned, 10 tracks, trimmed mean | 52% (2096 of 4000) | 111 of 200 | 79% (3175 of 4000) | 76% (3035 of 4000) |
| change of family halfway | Fixed rules | 6% (251 of 4000) | 68 of 200 | 83% (3308 of 4000) | 18% (717 of 4000) |
| change of family halfway | Re-tuned rules | 22% (887 of 4000) | 75 of 200 | 75% (2995 of 4000) | 65% (2593 of 4000) |
| change of family halfway | Single-track TonePredictor | 23% (904 of 4000) | 75 of 200 | 54% (2165 of 4000) | 75% (2986 of 4000) |
| change of family halfway | Rules, 10 tracks, trimmed mean | 51% (2049 of 4000) | 150 of 200 | 84% (3372 of 4000) | 81% (3256 of 4000) |
| change of family halfway | Learned, 10 tracks, trimmed mean | 61% (2432 of 4000) | 169 of 200 | 84% (3377 of 4000) | 89% (3556 of 4000) |
| one song on repeat | Fixed rules | 17% (680 of 4000) | 34 of 200 | 71% (2860 of 4000) | 15% (600 of 4000) |
| one song on repeat | Re-tuned rules | 28% (1120 of 4000) | 56 of 200 | 49% (1960 of 4000) | 59% (2360 of 4000) |
| one song on repeat | Single-track TonePredictor | 35% (1400 of 4000) | 70 of 200 | 41% (1660 of 4000) | 57% (2300 of 4000) |
| one song on repeat | Rules, 10 tracks, trimmed mean | 0% (0 of 4000) | 0 of 200 | 0% (0 of 4000) | 0% (0 of 4000) |
| one song on repeat | Learned, 10 tracks, trimmed mean | 0% (0 of 4000) | 0 of 200 | 0% (0 of 4000) | 0% (0 of 4000) |
| four songs on repeat | Fixed rules | 17% (700 of 4000) | 99 of 200 | 76% (3050 of 4000) | 18% (735 of 4000) |
| four songs on repeat | Re-tuned rules | 28% (1130 of 4000) | 138 of 200 | 62% (2490 of 4000) | 64% (2570 of 4000) |
| four songs on repeat | Single-track TonePredictor | 30% (1190 of 4000) | 148 of 200 | 43% (1720 of 4000) | 63% (2520 of 4000) |
| four songs on repeat | Rules, 10 tracks, trimmed mean | 0% (0 of 4000) | 0 of 200 | 0% (0 of 4000) | 0% (0 of 4000) |
| four songs on repeat | Learned, 10 tracks, trimmed mean | 0% (0 of 4000) | 0 of 200 | 0% (0 of 4000) | 0% (0 of 4000) |
| quiet passages | Fixed rules | 12% (493 of 4000) | 185 of 200 | 46% (1835 of 4000) | 15% (601 of 4000) |
| quiet passages | Re-tuned rules | 19% (775 of 4000) | 199 of 200 | 26% (1047 of 4000) | 40% (1594 of 4000) |
| quiet passages | Single-track TonePredictor | 33% (1309 of 4000) | 200 of 200 | 39% (1560 of 4000) | 59% (2374 of 4000) |
| quiet passages | Rules, 10 tracks, trimmed mean | 33% (1338 of 4000) | 139 of 200 | 100% (3990 of 4000) | 98% (3913 of 4000) |
| quiet passages | Learned, 10 tracks, trimmed mean | 32% (1298 of 4000) | 144 of 200 | 99% (3974 of 4000) | 99% (3975 of 4000) |
| every third track silent | Fixed rules | 16% (420 of 2600) | 171 of 200 | 70% (1815 of 2600) | 17% (453 of 2600) |
| every third track silent | Re-tuned rules | 28% (741 of 2600) | 196 of 200 | 51% (1338 of 2600) | 62% (1602 of 2600) |
| every third track silent | Single-track TonePredictor | 34% (872 of 2600) | 198 of 200 | 40% (1034 of 2600) | 56% (1463 of 2600) |
| every third track silent | Rules, 10 tracks, trimmed mean | 21% (557 of 2600) | 93 of 200 | 77% (2000 of 2600) | 76% (1969 of 2600) |
| every third track silent | Learned, 10 tracks, trimmed mean | 22% (560 of 2600) | 104 of 200 | 77% (1998 of 2600) | 77% (1995 of 2600) |
| 70% bass-heavy on purpose | Fixed rules | 74% (2974 of 4000) | 200 of 200 | 93% (3730 of 4000) | 5% (189 of 4000) |
| 70% bass-heavy on purpose | Re-tuned rules | 73% (2914 of 4000) | 200 of 200 | 92% (3680 of 4000) | 19% (770 of 4000) |
| 70% bass-heavy on purpose | Single-track TonePredictor | 72% (2899 of 4000) | 200 of 200 | 50% (1994 of 4000) | 27% (1094 of 4000) |
| 70% bass-heavy on purpose | Rules, 10 tracks, trimmed mean | 100% (3995 of 4000) | 200 of 200 | 100% (4000 of 4000) | 10% (413 of 4000) |
| 70% bass-heavy on purpose | Learned, 10 tracks, trimmed mean | 100% (3998 of 4000) | 200 of 200 | 100% (4000 of 4000) | 15% (614 of 4000) |
| 70% bright on purpose | Fixed rules | 26% (1032 of 4000) | 199 of 200 | 64% (2541 of 4000) | 74% (2968 of 4000) |
| 70% bright on purpose | Re-tuned rules | 75% (2983 of 4000) | 200 of 200 | 26% (1036 of 4000) | 91% (3654 of 4000) |
| 70% bright on purpose | Single-track TonePredictor | 74% (2954 of 4000) | 200 of 200 | 31% (1256 of 4000) | 33% (1319 of 4000) |
| 70% bright on purpose | Rules, 10 tracks, trimmed mean | 99% (3978 of 4000) | 200 of 200 | 100% (4000 of 4000) | 100% (4000 of 4000) |
| 70% bright on purpose | Learned, 10 tracks, trimmed mean | 99% (3969 of 4000) | 200 of 200 | 55% (2205 of 4000) | 100% (4000 of 4000) |

## Time to detect

Mixed listening, fault from the first second. Seconds are for these 30 s tracks. The last column is for songs of 3.5 minutes, and only makes sense for detectors that wait for whole tracks.

| Detector | Fault | Ever found | Median | 9 in 10 found within | Median with whole songs |
| --- | --- | --- | --- | --- | --- |
| Fixed rules | bass +6 dB | 200 of 200 | 24 s | 94 s | - |
| Fixed rules | bass +9 dB | 200 of 200 | 3 s | 63 s | - |
| Fixed rules | highs +6 dB | 199 of 200 | 153 s | 483 s | - |
| Fixed rules | highs +9 dB | 199 of 200 | 121 s | 393 s | - |
| Re-tuned rules | bass +6 dB | 200 of 200 | 63 s | 214 s | - |
| Re-tuned rules | bass +9 dB | 200 of 200 | 19 s | 93 s | - |
| Re-tuned rules | highs +6 dB | 200 of 200 | 33 s | 93 s | - |
| Re-tuned rules | highs +9 dB | 200 of 200 | 7 s | 63 s | - |
| Single-track TonePredictor | bass +6 dB | 200 of 200 | 94 s | 304 s | - |
| Single-track TonePredictor | bass +9 dB | 200 of 200 | 33 s | 105 s | - |
| Single-track TonePredictor | highs +6 dB | 200 of 200 | 34 s | 98 s | - |
| Single-track TonePredictor | highs +9 dB | 200 of 200 | 10 s | 65 s | - |
| Rules, 10 tracks, trimmed mean | bass +6 dB | 200 of 200 | 301 s | 301 s | 35 min |
| Rules, 10 tracks, trimmed mean | bass +9 dB | 200 of 200 | 301 s | 301 s | 35 min |
| Rules, 10 tracks, trimmed mean | highs +6 dB | 197 of 200 | 301 s | 511 s | 35 min |
| Rules, 10 tracks, trimmed mean | highs +9 dB | 200 of 200 | 301 s | 301 s | 35 min |
| Learned, 10 tracks, trimmed mean | bass +6 dB | 200 of 200 | 301 s | 331 s | 35 min |
| Learned, 10 tracks, trimmed mean | bass +9 dB | 200 of 200 | 301 s | 301 s | 35 min |
| Learned, 10 tracks, trimmed mean | highs +6 dB | 199 of 200 | 301 s | 481 s | 35 min |
| Learned, 10 tracks, trimmed mean | highs +9 dB | 200 of 200 | 301 s | 301 s | 35 min |

## Time to recover

A +9 dB fault goes away after track 12, or the listener moves to a second device without one. *Tracks to let go* counts the tracks from the change until the cut on that band is off for a whole track, among sessions where it was on at the change.

| Detector | Change | On at the change | Median tracks to let go | Never let go in 18 tracks |
| --- | --- | --- | --- | --- |
| Fixed rules | bass +9 dB, fault gone | 160 of 200 | 0 | 0 of 160 |
| Fixed rules | highs +9 dB, fault gone | 48 of 200 | 0 | 0 of 48 |
| Fixed rules | bass +9 dB, new device | 160 of 200 | 0 | 0 of 160 |
| Fixed rules | highs +9 dB, new device | 48 of 200 | 0 | 0 of 48 |
| Re-tuned rules | bass +9 dB, fault gone | 128 of 200 | 0 | 0 of 128 |
| Re-tuned rules | highs +9 dB, fault gone | 129 of 200 | 0 | 0 of 129 |
| Re-tuned rules | bass +9 dB, new device | 128 of 200 | 0 | 0 of 128 |
| Re-tuned rules | highs +9 dB, new device | 129 of 200 | 0 | 0 of 129 |
| Single-track TonePredictor | bass +9 dB, fault gone | 98 of 200 | 0 | 0 of 98 |
| Single-track TonePredictor | highs +9 dB, fault gone | 122 of 200 | 0 | 0 of 122 |
| Single-track TonePredictor | bass +9 dB, new device | 98 of 200 | 0 | 0 of 98 |
| Single-track TonePredictor | highs +9 dB, new device | 122 of 200 | 0 | 0 of 122 |
| Rules, 10 tracks, trimmed mean | bass +9 dB, fault gone | 198 of 200 | 10 | 39 of 198 |
| Rules, 10 tracks, trimmed mean | highs +9 dB, fault gone | 195 of 200 | 9 | 20 of 195 |
| Rules, 10 tracks, trimmed mean | bass +9 dB, new device | 198 of 200 | 0 | 0 of 198 |
| Rules, 10 tracks, trimmed mean | highs +9 dB, new device | 195 of 200 | 0 | 0 of 195 |
| Learned, 10 tracks, trimmed mean | bass +9 dB, fault gone | 198 of 200 | 9 | 19 of 198 |
| Learned, 10 tracks, trimmed mean | highs +9 dB, fault gone | 197 of 200 | 9 | 16 of 197 |
| Learned, 10 tracks, trimmed mean | bass +9 dB, new device | 198 of 200 | 0 | 0 of 198 |
| Learned, 10 tracks, trimmed mean | highs +9 dB, new device | 197 of 200 | 0 | 0 of 197 |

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
