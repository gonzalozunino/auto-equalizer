# Search: final run on sealed families

Written by `tools/adaptive-model` (`search final`). The conditions are in [search.md](search.md).

**Both sets pass every condition.**

## Sealed families written by hand

120 synthetic sources from 10 families (6 balanced, 2 bass-heavy and 2 bright on purpose). 200 sessions of each kind, tracks 11 to 30 counted.

### Mixed listening

| Detector | False: either | False: bass | False: highs | Bass +6 found | Bass +9 found | Highs +6 found | Highs +9 found |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Fixed rules | 12% (491 of 4000) | 12% (491 of 4000) | 0% (0 of 4000) | 29% (1160 of 4000) | 49% (1974 of 4000) | 19% (750 of 4000) | 27% (1077 of 4000) |
| Re-tuned rules | 28% (1119 of 4000) | 7% (270 of 4000) | 21% (849 of 4000) | 21% (840 of 4000) | 27% (1078 of 4000) | 41% (1640 of 4000) | 62% (2463 of 4000) |
| Single-track TonePredictor | 28% (1129 of 4000) | 6% (248 of 4000) | 22% (881 of 4000) | 17% (672 of 4000) | 21% (852 of 4000) | 40% (1610 of 4000) | 59% (2363 of 4000) |
| Rules, 10 tracks, trimmed mean | 19% (751 of 4000) | 5% (187 of 4000) | 14% (569 of 4000) | 74% (2975 of 4000) | 97% (3861 of 4000) | 73% (2920 of 4000) | 96% (3828 of 4000) |
| Learned, 10 tracks, trimmed mean | 22% (866 of 4000) | 14% (548 of 4000) | 8% (318 of 4000) | 79% (3154 of 4000) | 96% (3855 of 4000) | 74% (2977 of 4000) | 99% (3948 of 4000) |
| Fixed rules + 15 tracks | 12% (491 of 4000) | 12% (491 of 4000) | 0% (0 of 4000) | 29% (1167 of 4000) | 55% (2210 of 4000) | 19% (750 of 4000) | 38% (1538 of 4000) |

Difference with the fixed rules, with 95% intervals from 200 rounds that draw the families again. Recall is over +6 and +9 dB.

| Detector | False: either | Bass recall | High recall |
| --- | --- | --- | --- |
| Re-tuned rules | +16 (-7 to +45) | -15 (-29 to -5) | +28 (+7 to +49) |
| Single-track TonePredictor | +16 (-7 to +45) | -20 (-35 to -7) | +27 (+8 to +48) |
| Rules, 10 tracks, trimmed mean | +7 (-9 to +65) | +46 (+14 to +54) | +62 (+16 to +82) |
| Learned, 10 tracks, trimmed mean | +9 (-8 to +64) | +48 (+14 to +64) | +64 (+26 to +84) |
| Fixed rules + 15 tracks | 0 (0 to 0) | +3 (0 to +6) | +6 (0 to +11) |

Tracks with the wrong band cut, over +6 and +9 dB.

| Detector | Highs cut with a bass fault | Bass cut with a high fault |
| --- | --- | --- |
| Fixed rules | 0% (0 of 8000) | 9% (740 of 8000) |
| Re-tuned rules | 12% (991 of 8000) | 6% (518 of 8000) |
| Single-track TonePredictor | 18% (1471 of 8000) | 6% (486 of 8000) |
| Rules, 10 tracks, trimmed mean | 1% (79 of 8000) | 2% (135 of 8000) |
| Learned, 10 tracks, trimmed mean | 1% (45 of 8000) | 1% (48 of 8000) |
| Fixed rules + 15 tracks | 0% (0 of 8000) | 9% (753 of 8000) |

The other detectors with their on levels moved **on these families** until neither band has more false activations than the fixed rules. For analysis only.

| Detector | False: either | False: bass | False: highs | Bass recall | High recall |
| --- | --- | --- | --- | --- | --- |
| Fixed rules (as is) | 12.3% | 12.3% | 0.0% | 39% | 23% |
| Re-tuned rules | 12.3% | 12.3% | 0.0% | 40% | 28% |
| Single-track TonePredictor | 12.1% | 12.1% | 0.0% | 48% | 24% |
| Rules, 10 tracks, trimmed mean | 12.3% | 12.3% | 0.0% | 94% | 27% |
| Learned, 10 tracks, trimmed mean | 12.2% | 12.2% | 0.0% | 86% | 21% |
| Fixed rules + 15 tracks (as is) | 12.3% | 12.3% | 0.0% | 42% | 29% |

### By kind of listening

Faults are +9 dB. The last two kinds don't count for the conditions.

| Listening | Detector | False: either | False: bass | False: highs | Bass found | Highs found |
| --- | --- | --- | --- | --- | --- | --- |
| mixed | Fixed rules | 12% (491 of 4000) | 12% (491 of 4000) | 0% (0 of 4000) | 49% (1974 of 4000) | 27% (1077 of 4000) |
| mixed | Fixed rules + 15 tracks | 12% (491 of 4000) | 12% (491 of 4000) | 0% (0 of 4000) | 55% (2210 of 4000) | 38% (1538 of 4000) |
| one family | Fixed rules | 3% (128 of 4000) | 3% (128 of 4000) | 0% (0 of 4000) | 48% (1938 of 4000) | 18% (720 of 4000) |
| one family | Fixed rules + 15 tracks | 3% (128 of 4000) | 3% (128 of 4000) | 0% (0 of 4000) | 48% (1938 of 4000) | 18% (720 of 4000) |
| change of family halfway | Fixed rules | 5% (185 of 4000) | 5% (185 of 4000) | 0% (0 of 4000) | 46% (1848 of 4000) | 19% (760 of 4000) |
| change of family halfway | Fixed rules + 15 tracks | 5% (185 of 4000) | 5% (185 of 4000) | 0% (0 of 4000) | 46% (1848 of 4000) | 19% (760 of 4000) |
| one song on repeat | Fixed rules | 12% (480 of 4000) | 12% (480 of 4000) | 0% (0 of 4000) | 44% (1760 of 4000) | 28% (1120 of 4000) |
| one song on repeat | Fixed rules + 15 tracks | 12% (480 of 4000) | 12% (480 of 4000) | 0% (0 of 4000) | 44% (1760 of 4000) | 28% (1120 of 4000) |
| four songs on repeat | Fixed rules | 11% (455 of 4000) | 11% (455 of 4000) | 0% (0 of 4000) | 49% (1945 of 4000) | 27% (1075 of 4000) |
| four songs on repeat | Fixed rules + 15 tracks | 11% (455 of 4000) | 11% (455 of 4000) | 0% (0 of 4000) | 49% (1945 of 4000) | 27% (1075 of 4000) |
| quiet passages | Fixed rules | 5% (205 of 4000) | 5% (205 of 4000) | 0% (0 of 4000) | 26% (1041 of 4000) | 21% (825 of 4000) |
| quiet passages | Fixed rules + 15 tracks | 5% (205 of 4000) | 5% (205 of 4000) | 0% (0 of 4000) | 32% (1280 of 4000) | 28% (1109 of 4000) |
| every third track silent | Fixed rules | 13% (338 of 2600) | 13% (338 of 2600) | 0% (0 of 2600) | 45% (1160 of 2600) | 24% (637 of 2600) |
| every third track silent | Fixed rules + 15 tracks | 13% (338 of 2600) | 13% (338 of 2600) | 0% (0 of 2600) | 48% (1240 of 2600) | 29% (747 of 2600) |
| 70% bass-heavy on purpose | Fixed rules | 72% (2885 of 4000) | 72% (2885 of 4000) | 0% (0 of 4000) | 86% (3434 of 4000) | 5% (214 of 4000) |
| 70% bass-heavy on purpose | Fixed rules + 15 tracks | 72% (2885 of 4000) | 72% (2885 of 4000) | 0% (0 of 4000) | 91% (3636 of 4000) | 5% (214 of 4000) |
| 70% bright on purpose | Fixed rules | 1% (47 of 4000) | 1% (47 of 4000) | 0% (0 of 4000) | 50% (2003 of 4000) | 77% (3098 of 4000) |
| 70% bright on purpose | Fixed rules + 15 tracks | 1% (47 of 4000) | 1% (47 of 4000) | 0% (0 of 4000) | 50% (2003 of 4000) | 85% (3410 of 4000) |
| only bass-heavy | Fixed rules | 100% (4000 of 4000) | 100% (4000 of 4000) | 0% (0 of 4000) | 100% (4000 of 4000) | 0% (0 of 4000) |
| only bass-heavy | Fixed rules + 15 tracks | 100% (4000 of 4000) | 100% (4000 of 4000) | 0% (0 of 4000) | 100% (4000 of 4000) | 0% (0 of 4000) |
| only bright | Fixed rules | 0% (0 of 4000) | 0% (0 of 4000) | 0% (0 of 4000) | 54% (2152 of 4000) | 100% (4000 of 4000) |
| only bright | Fixed rules + 15 tracks | 0% (0 of 4000) | 0% (0 of 4000) | 0% (0 of 4000) | 54% (2152 of 4000) | 100% (4000 of 4000) |

### Time to detect and to recover

Mixed listening. The evidence needs 15 different tracks: about 53 minutes of whole songs. Before that, the candidate is the fixed rules. To recover, a +9 dB fault goes away after track 20, or the listener moves to a second device without one.

| Detector | Fault | Tracks 1-15 found | Tracks 16-30 found | Fault gone: median tracks to let go | Fault gone: never let go in 10 tracks | New device: median tracks to let go |
| --- | --- | --- | --- | --- | --- | --- |
| Fixed rules | bass +6 dB | 30% | 29% | 0 | 0 of 62 | 0 |
| Fixed rules | bass +9 dB | 49% | 49% | 0 | 0 of 102 | 0 |
| Fixed rules | highs +6 dB | 19% | 19% | 0 | 0 of 37 | 0 |
| Fixed rules | highs +9 dB | 27% | 28% | 0 | 0 of 55 | 0 |
| Fixed rules + 15 tracks | bass +6 dB | 30% | 29% | 0 | 0 of 63 | 0 |
| Fixed rules + 15 tracks | bass +9 dB | 49% | 57% | 0 | 1 of 119 | 0 |
| Fixed rules + 15 tracks | highs +6 dB | 19% | 19% | 0 | 0 of 37 | 0 |
| Fixed rules + 15 tracks | highs +9 dB | 27% | 43% | 0 | 0 of 85 | 0 |

### Conditions

47 of the 47 comparisons in conditions 1 to 4 pass. The five with the least room, in points (negative fails):

| Comparison | Room |
| --- | --- |
| false, mixed | 0.0 |
| bass cut with a high fault | 0.8 |
| false, mixed, highs | 1.0 |
| highs cut with a bass fault | 1.0 |
| false, mixed, bass | 1.0 |

Condition 5, a clear gain: pass (bass: at least 0.0 points, highs: at least 0.1).

**All conditions pass.**

## Sealed generated families

480 synthetic sources from 40 families (28 balanced, 6 bass-heavy and 6 bright on purpose). 200 sessions of each kind, tracks 11 to 30 counted.

### Mixed listening

| Detector | False: either | False: bass | False: highs | Bass +6 found | Bass +9 found | Highs +6 found | Highs +9 found |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Fixed rules | 9% (375 of 4000) | 7% (289 of 4000) | 2% (86 of 4000) | 32% (1274 of 4000) | 51% (2047 of 4000) | 12% (485 of 4000) | 25% (991 of 4000) |
| Re-tuned rules | 31% (1233 of 4000) | 4% (175 of 4000) | 26% (1058 of 4000) | 19% (748 of 4000) | 35% (1402 of 4000) | 51% (2026 of 4000) | 68% (2738 of 4000) |
| Single-track TonePredictor | 27% (1068 of 4000) | 4% (171 of 4000) | 23% (904 of 4000) | 16% (659 of 4000) | 29% (1177 of 4000) | 56% (2239 of 4000) | 78% (3132 of 4000) |
| Rules, 10 tracks, trimmed mean | 23% (927 of 4000) | 1% (54 of 4000) | 22% (873 of 4000) | 79% (3177 of 4000) | 99% (3964 of 4000) | 92% (3680 of 4000) | 100% (3999 of 4000) |
| Learned, 10 tracks, trimmed mean | 21% (822 of 4000) | 4% (141 of 4000) | 17% (681 of 4000) | 69% (2779 of 4000) | 94% (3764 of 4000) | 95% (3809 of 4000) | 100% (4000 of 4000) |
| Fixed rules + 15 tracks | 9% (369 of 4000) | 7% (289 of 4000) | 2% (80 of 4000) | 33% (1308 of 4000) | 54% (2141 of 4000) | 18% (719 of 4000) | 43% (1701 of 4000) |

Difference with the fixed rules, with 95% intervals from 200 rounds that draw the families again. Recall is over +6 and +9 dB.

| Detector | False: either | Bass recall | High recall |
| --- | --- | --- | --- |
| Re-tuned rules | +21 (+9 to +34) | -15 (-18 to -11) | +41 (+30 to +50) |
| Single-track TonePredictor | +17 (+8 to +28) | -19 (-24 to -14) | +49 (+37 to +59) |
| Rules, 10 tracks, trimmed mean | +14 (-3 to +42) | +48 (+40 to +53) | +78 (+65 to +82) |
| Learned, 10 tracks, trimmed mean | +11 (-2 to +38) | +40 (+30 to +51) | +79 (+71 to +84) |
| Fixed rules + 15 tracks | 0 (-1 to 0) | +2 (0 to +5) | +12 (+6 to +17) |

Tracks with the wrong band cut, over +6 and +9 dB.

| Detector | Highs cut with a bass fault | Bass cut with a high fault |
| --- | --- | --- |
| Fixed rules | 0% (10 of 8000) | 6% (462 of 8000) |
| Re-tuned rules | 8% (645 of 8000) | 4% (297 of 8000) |
| Single-track TonePredictor | 12% (993 of 8000) | 4% (300 of 8000) |
| Rules, 10 tracks, trimmed mean | 1% (84 of 8000) | 0% (33 of 8000) |
| Learned, 10 tracks, trimmed mean | 1% (112 of 8000) | 0% (6 of 8000) |
| Fixed rules + 15 tracks | 0% (4 of 8000) | 6% (470 of 8000) |

The other detectors with their on levels moved **on these families** until neither band has more false activations than the fixed rules. For analysis only.

| Detector | False: either | False: bass | False: highs | Bass recall | High recall |
| --- | --- | --- | --- | --- | --- |
| Fixed rules (as is) | 9.4% | 7.2% | 2.1% | 42% | 18% |
| Re-tuned rules | 9.4% | 7.2% | 2.1% | 42% | 19% |
| Single-track TonePredictor | 9.4% | 7.2% | 2.1% | 39% | 18% |
| Rules, 10 tracks, trimmed mean | 9.2% | 7.1% | 2.1% | 96% | 76% |
| Learned, 10 tracks, trimmed mean | 9.2% | 7.2% | 2.1% | 88% | 81% |
| Fixed rules + 15 tracks (as is) | 9.2% | 7.2% | 2.0% | 43% | 30% |

### By kind of listening

Faults are +9 dB. The last two kinds don't count for the conditions.

| Listening | Detector | False: either | False: bass | False: highs | Bass found | Highs found |
| --- | --- | --- | --- | --- | --- | --- |
| mixed | Fixed rules | 9% (375 of 4000) | 7% (289 of 4000) | 2% (86 of 4000) | 51% (2047 of 4000) | 25% (991 of 4000) |
| mixed | Fixed rules + 15 tracks | 9% (369 of 4000) | 7% (289 of 4000) | 2% (80 of 4000) | 54% (2141 of 4000) | 43% (1701 of 4000) |
| one family | Fixed rules | 1% (48 of 4000) | 1% (48 of 4000) | 0% (0 of 4000) | 46% (1824 of 4000) | 22% (879 of 4000) |
| one family | Fixed rules + 15 tracks | 1% (48 of 4000) | 1% (48 of 4000) | 0% (0 of 4000) | 46% (1824 of 4000) | 22% (879 of 4000) |
| change of family halfway | Fixed rules | 1% (47 of 4000) | 1% (47 of 4000) | 0% (0 of 4000) | 47% (1883 of 4000) | 21% (859 of 4000) |
| change of family halfway | Fixed rules + 15 tracks | 1% (47 of 4000) | 1% (47 of 4000) | 0% (0 of 4000) | 47% (1883 of 4000) | 21% (859 of 4000) |
| one song on repeat | Fixed rules | 9% (340 of 4000) | 7% (300 of 4000) | 1% (40 of 4000) | 42% (1700 of 4000) | 24% (980 of 4000) |
| one song on repeat | Fixed rules + 15 tracks | 9% (340 of 4000) | 7% (300 of 4000) | 1% (40 of 4000) | 42% (1700 of 4000) | 24% (980 of 4000) |
| four songs on repeat | Fixed rules | 9% (365 of 4000) | 7% (280 of 4000) | 2% (85 of 4000) | 51% (2045 of 4000) | 25% (985 of 4000) |
| four songs on repeat | Fixed rules + 15 tracks | 9% (365 of 4000) | 7% (280 of 4000) | 2% (85 of 4000) | 51% (2045 of 4000) | 25% (985 of 4000) |
| quiet passages | Fixed rules | 6% (244 of 4000) | 5% (210 of 4000) | 1% (34 of 4000) | 33% (1338 of 4000) | 15% (589 of 4000) |
| quiet passages | Fixed rules + 15 tracks | 6% (239 of 4000) | 5% (210 of 4000) | 1% (29 of 4000) | 37% (1466 of 4000) | 39% (1562 of 4000) |
| every third track silent | Fixed rules | 9% (222 of 2600) | 7% (176 of 2600) | 2% (46 of 2600) | 44% (1155 of 2600) | 21% (545 of 2600) |
| every third track silent | Fixed rules + 15 tracks | 8% (220 of 2600) | 7% (176 of 2600) | 2% (44 of 2600) | 45% (1178 of 2600) | 31% (801 of 2600) |
| 70% bass-heavy on purpose | Fixed rules | 60% (2381 of 4000) | 60% (2381 of 4000) | 0% (0 of 4000) | 87% (3474 of 4000) | 4% (151 of 4000) |
| 70% bass-heavy on purpose | Fixed rules + 15 tracks | 60% (2381 of 4000) | 60% (2381 of 4000) | 0% (0 of 4000) | 90% (3599 of 4000) | 4% (151 of 4000) |
| 70% bright on purpose | Fixed rules | 17% (678 of 4000) | 0% (4 of 4000) | 17% (674 of 4000) | 19% (756 of 4000) | 79% (3173 of 4000) |
| 70% bright on purpose | Fixed rules + 15 tracks | 17% (675 of 4000) | 0% (4 of 4000) | 17% (671 of 4000) | 19% (756 of 4000) | 85% (3404 of 4000) |
| only bass-heavy | Fixed rules | 95% (3818 of 4000) | 95% (3818 of 4000) | 0% (0 of 4000) | 100% (4000 of 4000) | 0% (0 of 4000) |
| only bass-heavy | Fixed rules + 15 tracks | 95% (3818 of 4000) | 95% (3818 of 4000) | 0% (0 of 4000) | 100% (4000 of 4000) | 0% (0 of 4000) |
| only bright | Fixed rules | 28% (1128 of 4000) | 0% (0 of 4000) | 28% (1128 of 4000) | 6% (256 of 4000) | 100% (4000 of 4000) |
| only bright | Fixed rules + 15 tracks | 28% (1128 of 4000) | 0% (0 of 4000) | 28% (1128 of 4000) | 6% (256 of 4000) | 100% (4000 of 4000) |

### Time to detect and to recover

Mixed listening. The evidence needs 15 different tracks: about 53 minutes of whole songs. Before that, the candidate is the fixed rules. To recover, a +9 dB fault goes away after track 20, or the listener moves to a second device without one.

| Detector | Fault | Tracks 1-15 found | Tracks 16-30 found | Fault gone: median tracks to let go | Fault gone: never let go in 10 tracks | New device: median tracks to let go |
| --- | --- | --- | --- | --- | --- | --- |
| Fixed rules | bass +6 dB | 30% | 32% | 0 | 0 of 67 | 0 |
| Fixed rules | bass +9 dB | 48% | 52% | 0 | 0 of 105 | 0 |
| Fixed rules | highs +6 dB | 12% | 12% | 0 | 0 of 18 | 0 |
| Fixed rules | highs +9 dB | 23% | 25% | 0 | 0 of 44 | 0 |
| Fixed rules + 15 tracks | bass +6 dB | 30% | 33% | 0 | 0 of 69 | 0 |
| Fixed rules + 15 tracks | bass +9 dB | 48% | 55% | 0 | 0 of 109 | 0 |
| Fixed rules + 15 tracks | highs +6 dB | 12% | 20% | 1 | 1 of 32 | 0 |
| Fixed rules + 15 tracks | highs +9 dB | 23% | 48% | 2 | 5 of 88 | 0 |

### Conditions

47 of the 47 comparisons in conditions 1 to 4 pass. The five with the least room, in points (negative fails):

| Comparison | Room |
| --- | --- |
| false, mixed | 0.2 |
| bass cut with a high fault | 0.9 |
| false, mixed, bass | 1.0 |
| highs cut with a bass fault | 1.1 |
| false, mixed, highs | 1.2 |

Condition 5, a clear gain: pass (bass: at least 0.0 points, highs: at least 5.6).

**All conditions pass.**
