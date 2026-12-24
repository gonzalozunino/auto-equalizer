# Offline audio check

Run from the repository root with Python 3, NumPy and the Windows Equalizer APO installation.
The checks were exercised with Benchmark 1.4.2 and its English verbose output.

```powershell
python -B -m unittest discover -s tools -v
python tools/check_audio.py
```

The first command runs synthetic controls without APO. The second uses the current stable preset.
For a nonstandard installation use `--install "D:\EqualizerAPO"`. The tool expects the standard
`config` subdirectory and a single AutoEqualizer include. It stops if the preset changes during a run.
It creates temporary WAV files, sends them through Benchmark and deletes them after analysis.
It neither records nor plays sound and does not edit the configuration.

At 44.1 and 48 kHz, each channel gets ten isolated tones near full scale. The middle second of
each tone is compared with the configured graphic EQ gain plus preamp. A separate 1 kHz stereo
tone checks amplitude stability across 1,000 ten-millisecond windows. For each of ten seconds,
the spectrum excluding the fundamental is compared with the fundamental. This residual includes
16-bit quantization noise. The last second checks digital silence.

The smoke test flags gain errors above 0.5 dB, channel imbalance or level variation above
0.05 dB, a residual above −65 dBc, idle or silent samples over one quantization step, any
full-scale output sample or a reported peak at or above 0 dBFS. These are engineering checks
for the generated signals. They do not establish audibility or true-peak safety for arbitrary music.

Benchmark bypasses the physical playback path. Validate device routing, Bluetooth, preset transitions
and live Sound DNA comparisons separately. A pass only covers the configuration loaded for that run.
