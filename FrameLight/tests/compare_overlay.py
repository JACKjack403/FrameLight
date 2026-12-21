"""Standalone, windowed A/B test. Run in an interactive Windows desktop.

Both passes use the same D3D11 program and frame reader. The first omits the
overlay, the second enables it. All results go to a unique temporary directory.
Each pass is valid only when the probe has foreground focus and reports frames.
This test never starts v3 recording or changes the user's overlay preferences.
"""
import argparse
import csv
import ctypes as c
from ctypes import wintypes as w
import json
import os
from pathlib import Path
from statistics import median
import struct
import subprocess
import sys
import tempfile
import time

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent.parent / 'ApexCapture'))
from game_metrics import _Processes
from game_platform import IntelState, foreground, ms, u

u.FindWindowExW.argtypes = (w.HWND, w.HWND, w.LPCWSTR, w.LPCWSTR)
u.FindWindowExW.restype = w.HWND
u.IsWindowVisible.argtypes = (w.HWND,)
u.GetWindowLongW.argtypes = (w.HWND, c.c_int)


def overlay_style(pid):
    """Independently confirm the rendered test window is visible to Windows."""
    hwnd = None
    owner = w.DWORD()
    while True:
        hwnd = u.FindWindowExW(None, hwnd, None, 'FrameLight HUD')
        if not hwnd:
            return 0
        u.GetWindowThreadProcessId(hwnd, c.byref(owner))
        if owner.value == pid and u.IsWindowVisible(hwnd):
            return u.GetWindowLongW(hwnd, -20) & 0xffffffff


def build(folder):
    csc = Path(os.environ['WINDIR']) / 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    exe = folder / 'D3DProbe.exe'
    subprocess.run([str(csc), '/nologo', '/codepage:65001', '/optimize+',
                    '/target:winexe', '/platform:x64', '/out:' + str(exe),
                    str(HERE / 'D3DProbe.cs')], check=True, timeout=25)
    return exe


class CpuSamples:
    """Read cumulative CPU times from the same system snapshot as v3.

    Record the test app, its children and the existing PresentMon service.
    Time percentages use all logical processors as denominator. No process
    memory reads or GPU interfaces.
    """
    service_name = 'presentmonservice.exe'.encode('utf-16-le')

    def __init__(self, pid, shared=None):
        self.processes = _Processes(pid)
        self.shared = shared
        self.times = {}
        self.service_pids = set()
        self.fv = []
        self.styles = []

    def sample(self, now):
        out = {}
        proc = self.processes
        proc.poll(out)
        if 'fv_processes' not in out:
            return
        self.fv.append((now, out['fv_processes'], out.get('frameview_cycles')))
        # Windows x64 SYSTEM_PROCESS_INFORMATION, matching game_metrics._Processes.
        offset = 0
        base = c.addressof(proc.buf)
        while offset + 96 <= len(proc.buf):
            step, born, user, kernel, size, ptr, pid = proc.head.unpack_from(proc.buf, offset)
            parent, = struct.unpack_from('<Q', proc.buf, offset + 88)
            service = (size == len(self.service_name) and base <= ptr <= base + len(proc.buf) - size
                       and proc.buf[ptr - base:ptr - base + size].lower() == self.service_name)
            if service:
                self.service_pids.add(pid)
            if pid == proc.pid or parent == proc.pid or service or pid == self.shared:
                self.times.setdefault((pid, born), []).append((now, (user + kernel) / 10000))
            if not step or step < 96:
                break
            offset += step

    def percentage(self, pids, after):
        total = 0
        start = end = None
        for (pid, _), samples in self.times.items():
            if pid not in pids:
                continue
            valid = [(t, cpu) for t, cpu in samples if t >= after]
            if len(valid) < 2:
                continue
            total += valid[-1][1] - valid[0][1]
            start = valid[0][0] if start is None else min(start, valid[0][0])
            end = valid[-1][0] if end is None else max(end, valid[-1][0])
        if start is not None and end > start:
            return round(100 * total / ((end - start) * self.processes.n), 4)


def write_csv(path, columns, rows):
    with path.open('x', encoding='utf-8', newline='') as f:
        writer = csv.writer(f)
        writer.writerow(columns.split(','))
        writer.writerows(rows)


def read_csv(path):
    with path.open('r', encoding='utf-8-sig', newline='') as f:
        return list(csv.DictReader(f))


def real_rates(rows):
    # Independent reference from QPC times immediately before each Present().
    # The first three seconds contain setup and are excluded in both passes.
    result = {}
    for label, lo, hi in [('stable', 3000, 13000), ('drop', 13000, 16000),
                          ('recovered', 16000, 301000), ('overall', 3000, 301000)]:
        ticks = [float(row['qpc_ms']) for row in rows if lo <= float(row['elapsed_ms']) < hi]
        intervals = [b - a for a, b in zip(ticks, ticks[1:])]
        if intervals:
            tail = sorted(intervals, reverse=True)[:(len(intervals) + 99) // 100]
            result[label] = {'fps': round(1000 * len(intervals) / sum(intervals), 2),
                             'low': round(1000 * len(tail) / sum(tail), 2)}
    return result


def collect(folder, start, game, app, seconds, shared=None):
    cpu = CpuSamples(app.pid if app else -1, shared)
    try:
        state = IntelState()
    except OSError as exc:
        state = None
        print('IntelState unavailable:', exc, flush=True)
    samples = []
    next_cpu = 0
    while game.poll() is None:
        now = ms()
        if now > start + 1000 * seconds + 8000:
            raise TimeoutError('D3D target did not finish')
        if app and app.poll() is not None:
            raise RuntimeError('FrameLight exited before target: ' + str(app.returncode))
        if state:
            try:
                power = state.read()
            except OSError:
                state = None
                power = None
        else:
            power = None
        samples.append((now, int(foreground() == game.pid), power))
        if now >= next_cpu:
            cpu.sample(now)
            cpu.styles.append((now, overlay_style(app.pid) if app else 0))
            next_cpu = now + 250
        time.sleep(.018)
    write_csv(folder / 'power.csv', 'qpc_ms,foreground,igpu_state', samples)
    write_csv(folder / 'external.csv', 'qpc_ms,fv_count,fv_cycles_delta', cpu.fv)
    write_csv(folder / 'window.csv', 'qpc_ms,visible_hud_exstyle', cpu.styles)
    write_csv(folder / 'cpu.csv', 'pid,born,qpc_ms,cpu_ms',
              ((pid, born, t, val) for (pid, born), data in cpu.times.items() for t, val in data))
    return samples, cpu


def report(folder, start, game, app, samples, cpu, visible):
    frames = read_csv(folder / 'frames.csv')
    readings = read_csv(folder / 'probe.csv') if app else []
    valid = [r for r in readings if r['pid'] == str(game.pid) and float(r['frame_qpc_ms'] or 0) > 0]
    if app and not valid:
        raise ValueError('No frame updates for this PID')
    workers = {int(r['worker_pid']) for r in valid if r['worker_pid'].isdigit()}
    if cpu.shared:
        if app and (workers != {cpu.shared} or any(r['source'] != '2' for r in valid)):
            raise AssertionError('Display did not reuse the v3 reader')
        workers = {cpu.shared}
        import gzip
        with gzip.open(folder / 'frames.csv.gz','rt') as f:
            shared_count = sum(1 for _ in f)-1
        if shared_count < 600:
            raise AssertionError('Incomplete v3 record')
    warm = start + 3000
    power = [s for _, _, s in samples if s is not None]
    wakes = [round(t - start, 2) for (_, _, a), (t, _, b) in zip(samples, samples[1:])
             if a == 3 and b == 0]
    gaps = [round(b - a, 1) for a, b in zip(wakes, wakes[1:])]
    # Exclude startup and teardown between the final Present and process exit.
    focus = [f for t, f, _ in samples if warm <= t <= float(frames[-1]['qpc_ms'])]
    ages = [float(r['age_ms']) for r in valid if r['age_ms']]
    alert = [float(r['qpc_ms']) for r in valid if r['alert'] == '1']
    displayed = [r for r in valid if r['visible'] == '1']
    styles = [style for _, style in cpu.styles if style]
    def window(lo, hi):
        return [r for r in valid if lo <= float(r['frame_qpc_ms']) - start < hi]
    def fps(lo, hi):
        vals = [float(r['fps']) for r in window(lo, hi) if r['fps'].isdigit() and int(r['fps']) > 0]
        return median(vals) if vals else None
    summary = {
        'overlay': visible,
        'foreground_pct': round(sum(focus) * 100 / len(focus), 2) if focus else None,
        'app_cpu_pct_after_3s': cpu.percentage({app.pid}, warm) if app else None,
        'v3_frames': shared_count if cpu.shared else None,
        'worker_cpu_pct_after_3s': cpu.percentage(workers, warm),
        'presentmon_service_cpu_pct_after_3s': cpu.percentage(cpu.service_pids, warm),
        'presentmon_service_pids': sorted(cpu.service_pids),
        'logical_processors': cpu.processes.n,
        'D0_pct': round(power.count(0) * 100 / len(power), 3) if power else None,
        'power_samples': len(power),
        'wakes_ms': wakes if power else None,
        'gaps_450_to_650_ms': sum(450 <= n <= 650 for n in gaps) if power else None,
        'external_fv_samples': len(cpu.fv),
        'external_fv_present': sum(n > 0 for _, n, _ in cpu.fv) if cpu.fv else None,
        'external_fv_cycles': sum(n or 0 for _, _, n in cpu.fv) if any(n is not None for _, _, n in cpu.fv) else None,
        'reference_present_rates': real_rates(frames),
        'occluded_or_nonzero_presents': sum(r['present_result'] != '0' for r in frames),
        'updates': len(valid), 'source': sorted({r['source'] for r in valid}),
        'median_age_ms': round(median(ages), 2) if ages else None,
        'median_reported_fps_stable_drop_recovered': [fps(4000, 13000), fps(14100, 16000), fps(17500, 301000)],
        'low_updates': sum(r['low'].isdigit() and int(r['low']) > 0 for r in valid),
        'alert_updates': len(alert),
        'first_alert_ms_since_drop': round(alert[0] - start - 13000, 2) if alert else None,
        'visible_updates': len(displayed),
        'visible_hud_observations': len(styles),
        'window_styles': sorted(set(map(hex, styles))),
        'paint_count': max((int(r['paints'] or 0) for r in valid), default=0),
    }
    checks = {'foreground': bool(focus) and min(focus) == 1,
              'visible_as_requested': bool(displayed) == visible,
              'visible_in_windows': bool(styles) == visible,
              'noactivate_clickthrough_layered': all(style & 0x08080020 == 0x08080020 for style in styles),
              'low_received': not app or summary['low_updates'] > 0,
              'drop_detected': not app or any(r['alert'] == '1' for r in window(13000, 18000)),
              'power_coverage': len(power) == len(samples) > 0,
              'worker_cpu_readable': summary['worker_cpu_pct_after_3s'] is not None}
    summary['failed_checks'] = [k for k, v in checks.items() if not v]
    data = json.dumps(summary, ensure_ascii=False, indent=2)
    (folder / 'summary.json').write_text(data, encoding='utf-8')
    print(data, flush=True)
    return summary


def run(folder, target, exe, seconds, visible, v3):
    folder.mkdir()
    path = folder / 'frames.csv'
    ready = folder / 'frames.csv.ready'
    print('Starting', folder, flush=True)
    game = subprocess.Popen([str(target), str(path), str(seconds)])
    app = reader = None
    try:
        deadline = time.monotonic() + 10
        while not ready.exists() or not ready.stat().st_size:
            if game.poll() is not None or time.monotonic() > deadline:
                raise RuntimeError('D3D target failed to initialize. See ' + str(path) + '.error')
            time.sleep(.02)
        start = float(ready.read_text(encoding='utf-8-sig'))
        if v3:
            from game_diagnostics import start_stream, stop_stream
            reader = start_stream(folder, game.pid, start)
            while not (folder/'stream.csv').is_file():
                if reader.poll() is not None or time.monotonic() > deadline:
                    raise RuntimeError('v3 did not start in the foreground')
                time.sleep(.02)
        if visible or not v3:
            app = subprocess.Popen([str(exe), '--probe', str(game.pid), str(int(visible)),
                                    str(folder / 'probe.csv')], cwd=exe.parent)
        samples, cpu = collect(folder, start, game, app, seconds, reader.pid if reader else None)
        if reader and reader.wait(timeout=6) != 0:
            raise RuntimeError('v3 frame collection failed')
        if game.returncode != 0 or (app and app.wait(timeout=8) != 0):
            raise RuntimeError('The probe or overlay exited abnormally')
        return report(folder, start, game, app, samples, cpu, visible)
    finally:
        if reader:
            stop_stream(reader)
        # Only the purpose-built child processes launched by this test.
        for child in game, app:
            if child is not None and child.poll() is None:
                try:
                    child.wait(timeout=2)
                except subprocess.TimeoutExpired:
                    child.terminate()
                    child.wait(timeout=3)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--app', type=Path, default=HERE.parent / 'FrameLight.exe')
    parser.add_argument('--seconds', type=int, default=25)
    parser.add_argument('--order', choices=['01', '10', '0', '1'], default='01')
    parser.add_argument('--build-only', action='store_true')
    parser.add_argument('--v3', action='store_true', help='Temporary v3 stream only vs. shared v3 + HUD')
    args = parser.parse_args()
    if not 22 <= args.seconds <= 300:
        parser.error('Expected 22 to 300 seconds per pass')
    if not args.build_only and not args.app.is_file():
        parser.error('FrameLight.exe missing. Specify --app explicitly.')
    root = Path(tempfile.mkdtemp(prefix='FrameLight-AB-'))
    print('Results:', root, flush=True)
    target = build(root)
    if args.build_only:
        return 0
    checks_failed = False
    for mode in args.order:
        result = run(root / ('capture' if mode == '0' else 'overlay'), target,
                     args.app.resolve(), args.seconds, mode == '1', args.v3)
        checks_failed |= bool(result['failed_checks'])
        if result['gaps_450_to_650_ms'] and result['gaps_450_to_650_ms'] >= 3:
            print('Repeated 450–650 ms intervals detected. Stop and inspect power.csv.')
            return 2
    return int(checks_failed)


if __name__ == '__main__':
    sys.exit(main())
