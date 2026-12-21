"""Headless D3DProbe A/B. A = Python, B = native TEST reader (pid epoch).

Only the simulated foreground check differs from normal standalone readers.
The test process stands in for the HUD, so its CPU and memory are excluded.
"""
import argparse
import json
import mmap
from pathlib import Path
from statistics import median
import struct
import subprocess
import sys
import tempfile
import time

import compare_overlay as ab
import game_live as live
from game_platform import games, IntelState, ms


class Samples(ab.CpuSamples):
    def __init__(self, pid):
        super().__init__(pid)
        self.extra = {}

    def sample(self, now):
        super().sample(now)
        if not self.fv or self.fv[-1][0] != now:
            return
        # Same SYSTEM_PROCESS_INFORMATION x64 snapshot as CpuSamples.
        p, pos = self.processes, 0
        while pos + 152 <= len(p.buf):
            step, born, _, _, _, _, pid = p.head.unpack_from(p.buf, pos)
            if pid == p.pid or pid in self.service_pids:
                private, cycles, ws = struct.unpack_from('<Q8xQ112xQ', p.buf, pos + 8)
                self.extra.setdefault((pid, born), []).append((now, cycles, ws, private))
            if step < 152:
                break
            pos += step

    def summary(self, pids, after):
        groups = [[r for r in rows if r[0] >= after]
                  for (pid, _), rows in self.extra.items() if pid in pids]
        if not groups or any(len(g) < 2 for g in groups):
            raise RuntimeError('Insufficient process samples')
        # Sum concurrent service processes when present. Reject a restart.
        if len({(g[0][0], g[-1][0]) for g in groups}) != 1:
            raise RuntimeError('Process set changed during benchmark')
        elapsed = groups[0][-1][0] - groups[0][0][0]
        cycles = sum(g[-1][1] - g[0][1] for g in groups)
        def mib(i):
            return round(median(sum(r[i] for r in rows) for rows in zip(*groups)) / 2**20, 3)
        return dict(cpu_pct=self.percentage(pids, after), cycles=cycles,
                    cycles_per_s=round(cycles * 1000 / elapsed), measured_ms=round(elapsed),
                    median_ws_mib=mib(2), median_private_ws_mib=mib(3))


def observe(mode, native, demo, start, seconds):
    power = IntelState()
    args = [str(demo.pid), '1']
    cmd = [str(native)] if mode == 'b' else [
        sys.executable, '-I', '-B', '-S', '-X', 'utf8', '-c',
        'import sys; sys.path.insert(0,sys.argv[1]); import game_live as g; '
        'pid=int(sys.argv[2]); fg=g.foreground; g.foreground=lambda:(fg(),pid)[1]; '
        'g.display_only(pid,int(sys.argv[3]))',
        str(Path(live.__file__).parent)]
    readings, states, wakes = [], [], []
    with mmap.mmap(-1, 512, tagname=live.BASE + str(demo.pid)) as page:
        begin = ms()
        live.REQUEST.pack_into(page, 0, 1, 25, begin, begin)
        child = subprocess.Popen(cmd + args, creationflags=subprocess.CREATE_NO_WINDOW)
        try:
            proc = Samples(child.pid)
            draw, sample, last, ticks = begin, begin, 0, 0
            while demo.poll() is None and ms() < start + seconds * 1000:
                now = ms()
                if now >= draw:
                    struct.pack_into('<d', page, 16, now)
                    seq = page[24:28]
                    epoch, pid, source, beat, frame, fps, low, red, state = live.RESULT.unpack_from(page, 28)
                    if not seq[0] & 1 and seq == page[24:28] and epoch == 1:
                        if state < 0:
                            raise RuntimeError(page[72:503].split(b'\0')[0].decode('utf-8', 'replace'))
                        if pid != child.pid or source != 1:
                            raise RuntimeError('Unexpected reader')
                        if state == 1 and frame > last and fps > 0:
                            readings.append((now, frame, fps, low, red))
                            last = frame
                    if child.poll() is not None:
                        raise RuntimeError(f'Reader exited early ({child.returncode})')
                    ticks += 1
                    draw += 100
                    if draw <= now:
                        draw = now + 100
                if now >= sample:
                    proc.sample(now)
                    sample = now + 250
                state = power.read()
                if states and states[-1] == 3 and state == 0:
                    wakes.append(round(now - start))
                states.append(state)
                time.sleep(max(.001, min(.018, (draw - ms()) / 1000)))
        finally:
            struct.pack_into('<I', page, 0, 0)
            try:
                child.wait(timeout=5)
            except subprocess.TimeoutExpired:
                child.terminate()
                child.wait(timeout=3)
                raise
    if child.returncode or not readings:
        raise RuntimeError(f'Reader failed ({child.returncode}) or no frames')
    lows = [t for t, _, _, low, _ in readings if low > 0]
    alerts = [t for t, _, _, _, red in readings if red]
    def fps_in(lo, hi):
        rates = [fps for _, frame, fps, _, _ in readings if lo <= frame - start < hi]
        return median(rates) if rates else None
    return dict(reader='python' if mode == 'a' else 'native',
                worker=proc.summary({child.pid}, start + 3000),
                service=proc.summary(proc.service_pids, start + 3000),
                ticks=ticks, updates=len(readings), low_updates=len(lows), red_updates=len(alerts),
                first_fps_ms=round(readings[0][0] - begin),
                first_low_ms=round(lows[0] - begin) if lows else None,
                drop_alert_ms=round(alerts[0] - start - 13000) if alerts else None,
                median_fps=[fps_in(4000, 13000), fps_in(14100, 16000), fps_in(17500, seconds * 1000)],
                median_age_ms=round(median(r[0] - r[1] for r in readings), 2),
                wakes_ms=wakes, power_samples=len(states), d0_pct=round(states.count(0)*100/len(states), 3),
                fv_present=sum(n > 0 for _, n, _ in proc.fv), fv_samples=len(proc.fv))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--native', required=True, type=Path)
    parser.add_argument('--order', default='abba')
    parser.add_argument('--seconds', type=int, default=30)
    parser.add_argument('--out', type=Path, required=True)
    args = parser.parse_args()
    if not args.order or set(args.order) - set('ab') or not 22 <= args.seconds <= 300:
        parser.error('Use a/b for order and 22–300 seconds per run')
    runs = []
    with tempfile.TemporaryDirectory(prefix='FrameLight-memory-') as folder:
        target = ab.build(Path(folder))
        for i, mode in enumerate(args.order):
            if games():
                raise SystemExit('Game already running')
            path = Path(folder) / f'{i}.csv'
            ready = path.with_suffix('.csv.ready')
            with subprocess.Popen([str(target), str(path), str(args.seconds), '--headless']) as demo:
                deadline = ms() + 5000
                while not ready.exists() or not ready.stat().st_size:
                    if demo.poll() is not None or ms() > deadline:
                        raise RuntimeError('D3DProbe failed to start')
                    time.sleep(.02)
                start = float(ready.read_text(encoding='utf-8-sig'))
                result = observe(mode, args.native.resolve(), demo, start, args.seconds)
                if demo.wait(timeout=5):
                    raise RuntimeError('D3DProbe failed')
            result['reference'] = ab.real_rates(ab.read_csv(path))
            runs.append(result)
            print(json.dumps(result), flush=True)
            args.out.write_text(json.dumps(dict(seconds=args.seconds, warmup_ms=3000, runs=runs),
                                           indent=2), encoding='utf-8')
            wakes = result['wakes_ms']
            if sum(450 <= b - a <= 650 for a, b in zip(wakes, wakes[1:])) >= 3:
                raise SystemExit('Repeated iGPU wakes detected')
            if not result['low_updates'] or not result['red_updates']:
                raise SystemExit('Missing low or drop alert')


if __name__ == '__main__':
    main()
