"""Compare the native reader with v3 without starting games or any live capture.

Build tests/stats_probe.cpp as a C++17 console executable, then run
python -B tests/stats_parity.py path/to/stats_probe.exe [path/to/records]
"""
import csv
import gzip
from pathlib import Path
import struct
import subprocess
import sys
import unittest

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parents[2] / 'ApexCapture'))
from game_live_stats import LiveStats
from test_game_live_stats import TestLiveStats


class Replay:
    """Trace inputs and Python results, then send the same sequence to C++."""
    def __init__(self, fps_ms=1000, low_ms=5000):
        self.reference = LiveStats(fps_ms=fps_ms, low_ms=low_ms)
        self.windows = [str(fps_ms), str(low_ms)]
        self.stream = bytearray()
        self.expected = []
        self.frames = 0
        self.chains = {}
        self.reset()
        self.threshold = 25

    def command(self, op, value=0, t=0., duration=0., chain=0):
        self.stream.extend(struct.pack('<ddQii', t, duration, chain, op, value))

    def reset(self):
        self.reference.reset()
        self.pid = None
        self.command(0)

    @property
    def threshold(self):
        return self.reference.threshold

    @threshold.setter
    def threshold(self, value):
        self.reference.threshold = value
        self.command(1, value)

    def feed(self, rows):
        self.reference.feed(rows)
        for t, pid, key, ms, shown, _ in rows:
            # Each native reader owns a single PID.
            if self.pid != pid:
                self.command(0)
                self.pid = pid
            chain = key if isinstance(key, int) else self.chains.setdefault(key, len(self.chains))
            self.command(2, int(shown is not None), t, ms, chain)
            self.frames += 1

    def snapshot(self):
        result = self.reference.snapshot()
        self.expected.append(tuple(-1 if x is None else x for x in result))
        self.command(3)
        return result

    def check(self, exe, name):
        out = subprocess.run([exe, *self.windows], input=self.stream, stdout=subprocess.PIPE, check=True, timeout=30)
        lines = out.stdout.splitlines()
        if len(lines) != len(self.expected):
            raise AssertionError(f'{name} expected {len(self.expected)} snapshots, got {len(lines)}')
        for i, (line, expected) in enumerate(zip(lines, self.expected)):
            t, fps, low, red = line.split()
            actual = (float(t), int(fps), int(low), int(red))
            if actual != expected:
                raise AssertionError(f'{name} snapshot {i} Python {expected}, C++ {actual}')
        print(f'{name}  {self.frames} frames  {len(lines)} snapshots OK')


def main(exe, records=None):
    exe = str(Path(exe).resolve(strict=True))
    # Reuse the reference tests, including reset, drop, threshold, hold,
    # warmup boundaries, interleaved swap chains, gaps and invalid timestamps.
    for name in unittest.defaultTestLoader.getTestCaseNames(TestLiveStats):
        case = TestLiveStats(name)
        case.live = Replay()
        getattr(case, name)()
        case.live.check(exe, name)
    for fps_ms in (100, 250, 500, 1000):
        for low_ms in (1000, 2000, 3000, 5000):
            replay = Replay(fps_ms, low_ms)
            t = 0
            for ms, count in [(20, 50), (10, 500), (50, 3), (10, 90), (20, 5), (5, 205)]:
                for _ in range(count):
                    t += ms
                    replay.feed([(t, 1, 1, ms, True, None)])
                _, fps, low, _ = replay.snapshot()
                if t == 1000:
                    assert fps == 50 and low == (50 if low_ms == 1000 else None)
                if t == 7150:
                    assert fps == {100: 50, 250: 80, 500: 90, 1000: 95}[fps_ms]
                    assert low == (50 if low_ms == 1000 else 20 if low_ms <= 3000 else 26)
            replay.check(exe, f'windows {fps_ms}/{low_ms}')
    if records:
        files = sorted(Path(records).glob('*/frames.csv.gz'))
        if not files:
            raise FileNotFoundError('No frames.csv.gz under the supplied records directory')
        for path in files:
            replay = Replay()
            with gzip.open(path, 'rt', encoding='utf-8-sig', newline='') as f:
                reader = csv.reader(f)
                next(reader)
                for t, pid, key, duration, shown, _ in reader:
                    replay.feed([(float(t), int(pid), int(key, 0), float(duration), shown or None, None)])
                    if replay.frames % 11 == 0:
                        replay.snapshot()
            replay.snapshot()
            replay.check(exe, path.parent.name)


if __name__ == '__main__':
    main(*sys.argv[1:])
