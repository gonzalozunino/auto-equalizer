# Adaptive EQ model: test results

Written by `tools/adaptive-model` (`evaluate`). 64 synthetic sources, 8 per family, 30 s each, 48000 Hz unless noted. Every count is a number of streams, and a stream counts as activated if the detector was on in at least one second. Synthetic sound only: nothing here shows an audible improvement.

## Balanced sources

A false activation is any bass or high activation on an unchanged source. Recall counts +6, +9 and +12 dB faults. Precision sets those against the unchanged sources and the faults of the other band.

| Detector | False activations | Bass precision | Bass recall | High precision | High recall |
| --- | --- | --- | --- | --- | --- |
| Fixed thresholds | 2 of 40 | 98% (84 right, 2 wrong) | 84 of 120 | 100% (18 right, 0 wrong) | 18 of 120 |
| Re-tuned thresholds | 4 of 40 | 100% (56 right, 0 wrong) | 56 of 120 | 94% (66 right, 4 wrong) | 66 of 120 |
| Model | 8 of 40 | 100% (51 right, 0 wrong) | 51 of 120 | 87% (76 right, 11 wrong) | 76 of 120 |

## By strength

Activations of the band that was raised. +2 dB counts as harmless and +4 dB as ambiguous.

| Detector | Band | +2 dB | +4 dB | +6 dB | +9 dB | +12 dB |
| --- | --- | --- | --- | --- | --- | --- |
| Fixed thresholds | bass | 3 of 40 | 7 of 40 | 22 of 40 | 30 of 40 | 32 of 40 |
| Fixed thresholds | high | 0 of 40 | 0 of 40 | 0 of 40 | 6 of 40 | 12 of 40 |
| Re-tuned thresholds | bass | 2 of 40 | 2 of 40 | 5 of 40 | 21 of 40 | 30 of 40 |
| Re-tuned thresholds | high | 7 of 40 | 8 of 40 | 15 of 40 | 21 of 40 | 30 of 40 |
| Model | bass | 2 of 40 | 2 of 40 | 2 of 40 | 19 of 40 | 30 of 40 |
| Model | high | 8 of 40 | 11 of 40 | 15 of 40 | 27 of 40 | 34 of 40 |

## By family

Faults are +9 dB. Families that aren't balanced are only played unchanged, so every activation there is false.

| Detector | Family | Kind | Unchanged: bass on | Unchanged: highs on | Bass fault found | High fault found |
| --- | --- | --- | --- | --- | --- | --- |
| Fixed thresholds | waltz | balanced | 0 of 8 | 0 of 8 | 7 of 8 | 0 of 8 |
| Fixed thresholds | FM keys | balanced | 0 of 8 | 0 of 8 | 7 of 8 | 0 of 8 |
| Fixed thresholds | drone and shaker | balanced | 2 of 8 | 0 of 8 | 8 of 8 | 0 of 8 |
| Fixed thresholds | dialogue | balanced | 0 of 8 | 0 of 8 | 0 of 8 | 0 of 8 |
| Fixed thresholds | hits | balanced | 0 of 8 | 0 of 8 | 8 of 8 | 6 of 8 |
| Fixed thresholds | bass solo | bass-heavy on purpose | 8 of 8 | 0 of 8 | - | - |
| Fixed thresholds | cymbals | bright on purpose | 0 of 8 | 1 of 8 | - | - |
| Fixed thresholds | bells | bare tones | 0 of 8 | 0 of 8 | - | - |
| Re-tuned thresholds | waltz | balanced | 0 of 8 | 0 of 8 | 4 of 8 | 0 of 8 |
| Re-tuned thresholds | FM keys | balanced | 0 of 8 | 0 of 8 | 6 of 8 | 1 of 8 |
| Re-tuned thresholds | drone and shaker | balanced | 0 of 8 | 0 of 8 | 6 of 8 | 7 of 8 |
| Re-tuned thresholds | dialogue | balanced | 0 of 8 | 0 of 8 | 0 of 8 | 5 of 8 |
| Re-tuned thresholds | hits | balanced | 0 of 8 | 4 of 8 | 5 of 8 | 8 of 8 |
| Re-tuned thresholds | bass solo | bass-heavy on purpose | 5 of 8 | 0 of 8 | - | - |
| Re-tuned thresholds | cymbals | bright on purpose | 0 of 8 | 8 of 8 | - | - |
| Re-tuned thresholds | bells | bare tones | 0 of 8 | 0 of 8 | - | - |
| Model | waltz | balanced | 0 of 8 | 0 of 8 | 4 of 8 | 3 of 8 |
| Model | FM keys | balanced | 0 of 8 | 0 of 8 | 4 of 8 | 3 of 8 |
| Model | drone and shaker | balanced | 0 of 8 | 0 of 8 | 6 of 8 | 8 of 8 |
| Model | dialogue | balanced | 0 of 8 | 0 of 8 | 0 of 8 | 5 of 8 |
| Model | hits | balanced | 0 of 8 | 8 of 8 | 5 of 8 | 8 of 8 |
| Model | bass solo | bass-heavy on purpose | 5 of 8 | 0 of 8 | - | - |
| Model | cymbals | bright on purpose | 0 of 8 | 8 of 8 | - | - |
| Model | bells | bare tones | 0 of 8 | 0 of 8 | - | - |

## Hard cases without a fault

Balanced sources. *New* leaves out the sources that already activated unchanged. The last columns are the share of seconds in which the model abstained or gave scores without confidence.

| Case | Fixed thresholds | New | Re-tuned thresholds | New | Model | New | Model abstains | Model undecided |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| clean | 2 of 40 | 0 | 4 of 40 | 0 | 8 of 40 | 0 | 9% | 71% |
| 2 dB more bass | 3 of 40 | 1 | 3 of 40 | 2 | 9 of 40 | 2 | 9% | 71% |
| 2 dB more highs | 2 of 40 | 0 | 7 of 40 | 3 | 8 of 40 | 0 | 9% | 70% |
| 2 dB less bass | 0 of 40 | 0 | 7 of 40 | 3 | 8 of 40 | 0 | 9% | 68% |
| 2 dB less highs | 2 of 40 | 0 | 1 of 40 | 0 | 6 of 40 | 0 | 9% | 76% |
| 18 dB quieter | 2 of 40 | 0 | 4 of 40 | 0 | 8 of 40 | 0 | 9% | 70% |
| 12 dB level jump | 2 of 40 | 0 | 4 of 40 | 0 | 8 of 40 | 0 | 9% | 70% |
| quiet passages | 2 of 40 | 0 | 4 of 40 | 0 | 8 of 40 | 0 | 70% | 23% |
| right channel inverted | 2 of 40 | 0 | 4 of 40 | 0 | 8 of 40 | 0 | 9% | 71% |
| clipped by 6 dB | 2 of 40 | 0 | 4 of 40 | 0 | 8 of 40 | 0 | 9% | 71% |
| clipped by 12 dB | 2 of 40 | 0 | 5 of 40 | 1 | 8 of 40 | 0 | 46% | 37% |
| 1 s bass spike, +15 dB | 2 of 40 | 0 | 4 of 40 | 0 | 8 of 40 | 0 | 10% | 71% |
| 2 s bass spike, +15 dB | 2 of 40 | 0 | 4 of 40 | 0 | 8 of 40 | 0 | 10% | 72% |
| 1 s high spike, +15 dB | 2 of 40 | 0 | 4 of 40 | 0 | 8 of 40 | 0 | 10% | 70% |
| 2 s high spike, +15 dB | 2 of 40 | 0 | 5 of 40 | 1 | 8 of 40 | 0 | 11% | 69% |
| bass and highs +15 dB in turns | 0 of 40 | 0 | 0 of 40 | 0 | 0 of 40 | 0 | 96% | 4% |

## Abstentions with a fault or an ambiguous change

| Case | Model abstains | Model undecided |
| --- | --- | --- |
| bass +6 dB | 10% | 81% |
| bass +9 dB | 10% | 67% |
| bass +12 dB | 10% | 41% |
| high +6 dB | 9% | 64% |
| high +9 dB | 9% | 49% |
| high +12 dB | 12% | 31% |
| bass +4 dB | 10% | 75% |
| high +4 dB | 9% | 71% |

## Time to detection

Seconds from the start of a +9 dB fault, among the sources that were off until then. *Slow* rises from 0 to +9 dB over 15 s; its time counts from the start of the rise.

| Detector | Fault | Found | Median | Slowest |
| --- | --- | --- | --- | --- |
| Fixed thresholds | bass | 27 of 38 | 3 | 15 |
| Fixed thresholds | high | 6 of 40 | 3 | 12 |
| Fixed thresholds | bass, slow | 26 of 38 | 11 | 21 |
| Fixed thresholds | high, slow | 6 of 40 | 15 | 18 |
| Re-tuned thresholds | bass | 21 of 40 | 5 | 17 |
| Re-tuned thresholds | high | 17 of 36 | 3 | 14 |
| Re-tuned thresholds | bass, slow | 20 of 40 | 16 | 23 |
| Re-tuned thresholds | high, slow | 16 of 36 | 15 | 20 |
| Model | bass | 18 of 40 | 7 | 17 |
| Model | high | 16 of 32 | 5 | 17 |
| Model | bass, slow | 17 of 40 | 17 | 23 |
| Model | high, slow | 15 of 32 | 17 | 23 |

## Sample rate

Balanced sources with the same notes and levels at each rate. Shares are the median over all seconds of the unchanged streams.

| Rate | Bass share | High share | Detector | False activations | Bass +9 dB found | High +9 dB found |
| --- | --- | --- | --- | --- | --- | --- |
| 44100 | 0.408 | 0.039 | Fixed thresholds | 2 of 40 | 30 of 40 | 5 of 40 |
| 44100 | 0.408 | 0.039 | Re-tuned thresholds | 3 of 40 | 21 of 40 | 20 of 40 |
| 44100 | 0.408 | 0.039 | Model | 8 of 40 | 19 of 40 | 25 of 40 |
| 48000 | 0.407 | 0.041 | Fixed thresholds | 2 of 40 | 30 of 40 | 6 of 40 |
| 48000 | 0.407 | 0.041 | Re-tuned thresholds | 4 of 40 | 21 of 40 | 21 of 40 |
| 48000 | 0.407 | 0.041 | Model | 8 of 40 | 19 of 40 | 27 of 40 |
| 96000 | 0.406 | 0.052 | Fixed thresholds | 2 of 40 | 30 of 40 | 9 of 40 |
| 96000 | 0.406 | 0.052 | Re-tuned thresholds | 8 of 40 | 21 of 40 | 29 of 40 |
| 96000 | 0.406 | 0.052 | Model | 8 of 40 | 19 of 40 | 27 of 40 |

## After a correction

The host cuts 2 dB while the detector is on, and the detector hears the result. One round trip is on, off and on again. *Activated* and *still on* (at the end of the stream) look at the band that was raised, or at either band for the unchanged sources. Switches count both bands.

| Detector | Case | Streams that activated | Still on | Streams with a round trip | Most switches in one stream |
| --- | --- | --- | --- | --- | --- |
| Fixed thresholds | clean | 2 of 40 | 2 | 0 | 1 |
| Fixed thresholds | bass +6 | 22 of 40 | 22 | 0 | 1 |
| Fixed thresholds | bass +9 | 30 of 40 | 30 | 0 | 1 |
| Fixed thresholds | high +6 | 0 of 40 | 0 | 0 | 0 |
| Fixed thresholds | high +9 | 6 of 40 | 6 | 0 | 1 |
| Re-tuned thresholds | clean | 4 of 40 | 4 | 0 | 1 |
| Re-tuned thresholds | bass +6 | 5 of 40 | 5 | 0 | 1 |
| Re-tuned thresholds | bass +9 | 21 of 40 | 21 | 0 | 1 |
| Re-tuned thresholds | high +6 | 15 of 40 | 15 | 0 | 1 |
| Re-tuned thresholds | high +9 | 21 of 40 | 21 | 0 | 1 |
| Model | clean | 8 of 40 | 8 | 0 | 1 |
| Model | bass +6 | 2 of 40 | 2 | 0 | 1 |
| Model | bass +9 | 19 of 40 | 19 | 0 | 1 |
| Model | high +6 | 15 of 40 | 14 | 0 | 2 |
| Model | high +9 | 27 of 40 | 25 | 4 | 6 |

## Confidence

Seconds with a score of 0.5 or more on balanced sources, split by confidence, and how many of them had a fault of that kind (6 dB or more for 3 s).

| Confidence | Seconds | Correct |
| --- | --- | --- |
| 0 to 0.1 | 1441 | 54% |
| 0.1 to 0.25 | 1446 | 35% |
| 0.25 to 0.5 | 1914 | 23% |
| 0.5 to 1 | 1639 | 81% |
