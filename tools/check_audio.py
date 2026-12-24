"""Read-only offline smoke test of the active AutoEqualizer preset. Requires NumPy."""

import argparse
import math
import os
from pathlib import Path
import re
import subprocess
import tempfile
import wave

import numpy as np


FREQUENCIES = (31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000)


def snapshot(folder):
    paths = [folder / name for name in ("config.txt", "AutoEqualizer.txt")]
    return [(p.stat().st_mtime_ns, p.read_bytes()) for p in paths]


def settings(files):
    def commands(data):
        return [s.strip() for s in data.decode("utf-8-sig").splitlines()
                if s.strip() and not s.lstrip().startswith("#")]

    if commands(files[0][1]) != ["Include: AutoEqualizer.txt"]:
        raise ValueError("Expected only the AutoEqualizer include in config.txt")
    preamp, graphic = commands(files[1][1])
    if not preamp.startswith("Preamp:") or not graphic.startswith("GraphicEQ:"):
        raise ValueError("Expected an AutoEqualizer preset")
    cut = float(preamp.split()[1])
    bands = [pair.split() for pair in graphic.split(":")[1].split(";")]
    if tuple(int(hz) for hz, _ in bands) != FREQUENCIES:
        raise ValueError("Unexpected band layout")
    return np.array([cut + float(gain) for _, gain in bands])


def signal(rate):
    # Two seconds per tone. Use the middle second for a whole number of cycles
    # away from the fades and the initial filter transient.
    t = np.arange(2 * rate) / rate
    envelope = np.clip(np.minimum(t, 2 - t) * 20, 0, 1)
    tones = np.concatenate([envelope * np.sin(2 * np.pi * f * t) for f in FREQUENCIES])
    audio = np.zeros((2 * len(tones) + 14 * rate, 2))
    audio[:len(tones), 0] = tones
    audio[len(tones):2 * len(tones), 1] = tones
    t = np.arange(12 * rate) / rate
    audio[-14 * rate:-2 * rate] = (np.sin(2 * np.pi * 1000 * t)
                                   * np.clip(np.minimum(t, 12 - t) * 20, 0, 1))[:, None]
    return np.rint(32760 * audio).astype("<i2")


def render(exe, folder, rate, source):
    src, dst = folder / "in.wav", folder / "out.wav"
    with wave.open(str(src), "wb") as out:
        out.setparams((2, 2, rate, 0, "NONE", "not compressed"))
        out.writeframes(source.tobytes())
    run = subprocess.run([exe, "--nopause", "-v", "-i", src, "-o", dst],
                         capture_output=True, timeout=60, check=True)
    log = (run.stdout + run.stderr).decode(errors="replace")
    peak = re.search(r"Max output level:\s*([\d.]+)", log)
    if not peak or "Graphic equalizer with 10 nodes" not in log:
        raise RuntimeError("Could not confirm APO processing.\n" + log[-1500:])
    with wave.open(str(dst), "rb") as out:
        if out.getparams()[:4] != (2, 2, rate, len(source)):
            raise ValueError("Unexpected Benchmark output format or length")
        samples = np.frombuffer(out.readframes(len(source)), dtype="<i2").reshape(-1, 2)
    return samples.astype(float), float(peak[1])


def measure(rate, source, result, peak, expected):
    def rms(x):
        return np.sqrt(np.mean(np.square(x, dtype=float), axis=0))

    gains = []
    leakage = 0
    for ch in range(2):
        levels = []
        for i in range(len(FREQUENCIES)):
            start = 2 * rate * (ch * len(FREQUENCIES) + i) + rate // 2
            block = slice(start, start + rate)
            levels.append(20 * math.log10(max(rms(result[block, ch]), 1e-12) / rms(source[block, ch])))
            leakage = max(leakage, np.max(np.abs(result[block, 1 - ch])))
        gains.append(levels)
    error = np.max(np.abs(np.array(gains) - expected))
    balance = np.max(np.abs(np.subtract(*gains)))
    # Ten seconds of steady 1 kHz, 10 ms windows (ten complete periods).
    steady = result[-13 * rate:-3 * rate].reshape(1000, rate // 100, 2)
    levels = 10 * np.log10(np.maximum(1e-24, np.mean(steady ** 2, axis=1)))
    drift = np.max(np.ptp(levels, axis=0))
    # Each 1 s block contains 1000 complete cycles. Remove only the fundamental.
    spectrum = np.fft.rfft(steady.reshape(10, rate, 2), axis=1)
    fundamental = np.abs(spectrum[:, 1000, :])
    spectrum[:, 1000, :] = 0
    spectrum[:, [0, -1], :] /= math.sqrt(2)
    residual = np.sqrt(np.sum(np.abs(spectrum) ** 2, axis=1))
    noise = 20 * math.log10(max(1e-12, np.max(residual / np.maximum(fundamental, 1e-12))))
    rails = np.count_nonzero((result <= -32768) | (result >= 32767))
    silence = np.max(np.abs(result[-rate:]))
    print(f"\n{rate} Hz | peak {20 * math.log10(max(peak, 1e-12)):.3f} dBFS | "
          f"max error {error:.3f} dB | stereo difference {balance:.4f} dB")
    print(f"1 kHz variation {drift:.5f} dB | idle channel {leakage:g} LSB | silence {silence:g} LSB")
    print(f"1 kHz residual {noise:.2f} dBc | full-scale samples {rails}")
    print("  Hz   target      L      R    (dB)")
    for hz, db, left, right in zip(FREQUENCIES, expected, *gains):
        print(f"{hz:5} {db:8.2f} {left:6.2f} {right:6.2f}")
    return (0 < peak < 1 and error <= 0.5 and balance <= 0.05 and drift <= 0.05
            and leakage <= 1 and silence <= 1 and np.all(fundamental > 0) and noise <= -65 and rails == 0)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--install", type=Path,
                        default=Path(os.environ["ProgramFiles"]) / "EqualizerAPO")
    args = parser.parse_args()
    config = args.install / "config"
    before = snapshot(config)
    expected = settings(before)
    passed = True
    with tempfile.TemporaryDirectory(prefix="ae-check-") as tmp:
        for rate in (44100, 48000):
            source = signal(rate)
            output, peak = render(args.install / "Benchmark.exe", Path(tmp), rate, source)
            if before != snapshot(config):
                raise RuntimeError("Preset changed during measurement. Repeat with a stable preset.")
            passed &= measure(rate, source, output, peak, expected)
    print("PASS" if passed else "CHECK RESULTS")
    return 0 if passed else 1


if __name__ == "__main__":
    raise SystemExit(main())
