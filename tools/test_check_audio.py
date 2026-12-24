"""Synthetic controls for check_audio. No APO installation or audio hardware needed."""

from contextlib import redirect_stdout
import io
import unittest

import numpy as np

from check_audio import FREQUENCIES, measure, signal


class AudioChecks(unittest.TestCase):
    rate = 44100

    @classmethod
    def setUpClass(cls):
        cls.source = signal(cls.rate)

    def setUp(self):
        self.output = self.source.astype(float) / 2

    def passes(self, peak=0.5):
        target = np.full(len(FREQUENCIES), 20 * np.log10(0.5))
        with redirect_stdout(io.StringIO()):
            return measure(self.rate, self.source, self.output, peak, target)

    def test_clean(self):
        self.assertTrue(self.passes())

    def test_lfo(self):
        t = np.arange(10 * self.rate) / self.rate
        self.output[-13*self.rate:-3*self.rate] *= (1 + 0.01 * np.sin(2 * np.pi * 3 * t))[:, None]
        self.assertFalse(self.passes())

    def test_crosstalk(self):
        self.output[:, 1] += self.output[:, 0] * 0.001
        self.assertFalse(self.passes())

    def test_harmonic(self):
        t = np.arange(10 * self.rate) / self.rate
        self.output[-13*self.rate:-3*self.rate, 0] += 100 * np.sin(2 * np.pi * 2000 * t)
        self.assertFalse(self.passes())

    def test_clipping(self):
        self.output[100] = 32767
        self.assertFalse(self.passes())

    def test_overload_before_export(self):
        self.assertFalse(self.passes(1.01))

    def test_wrong_gain(self):
        self.output *= 0.9
        self.assertFalse(self.passes())

    def test_noise_in_silence(self):
        self.output[-10, 1] = 24
        self.assertFalse(self.passes())
