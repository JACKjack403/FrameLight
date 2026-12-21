"""Exercise the real display reader on an invisible, self-owned D3D11 test.

No game, tray, settings, window activation or real session records. Repeat
reader startup once, including its PID lock and foreground epoch change.
"""
from pathlib import Path
import sys
sys.path.insert(0,str(Path(__file__).resolve().parent))
import compare_overlay as ab
import game_live as live
import game_presentmon as pm
from game_platform import games, ms, IntelState
import os, struct, time, json, tempfile, mmap, subprocess


def run():
    if games():
        raise SystemExit("Game already running, skipping synthetic test.")
    folder = Path(tempfile.mkdtemp(prefix='FrameLight-delivery-'))
    target = ab.build(folder)
    path = folder/'test.csv'
    ready = folder/'test.csv.ready'
    cpu = ab.CpuSamples(os.getpid())
    power = IntelState()
    with subprocess.Popen([str(target),str(path),'22','--headless']) as demo:
        deadline = ms()+5000
        while not ready.exists() or not ready.stat().st_size:
            if ms()>deadline or demo.poll() is not None:
                raise RuntimeError('No frame generator')
            time.sleep(.02)
        start = float(ready.read_text(encoding='utf-8-sig'))
        rows = []
        states = []
        wakes = []
        next_cpu = 0
        with mmap.mmap(-1,512,tagname=live.BASE+str(demo.pid)) as page:
            for epoch,until in [(1,6200),(2,22000)]:
                begin=ms()
                live.REQUEST.pack_into(page,0,epoch,25,begin,begin)
                prev=pub=0
                with live.Relay(demo.pid,recording=False) as relay,pm.Reader(demo.pid) as reader:
                    relay.feed([],ms())
                    relay.bind(reader)
                    next_batch=next_draw=0
                    try:
                        while demo.poll() is None and ms()-start<until:
                            now=ms()
                            if now>=next_batch:
                                relay.feed(list(reader.consume()),ms())
                                next_batch=ms()+80
                            if now>=next_draw:
                                now=ms()
                                struct.pack_into('<d',page,16,now)
                                key,worker,src,beat,t,fps,low,alert,state=live.RESULT.unpack_from(page,28)
                                if state<0:raise RuntimeError('Relay error')
                                if key==epoch and t>prev and fps>0:
                                    rows.append([epoch,now-begin,now-start,now-t,fps,low,alert])
                                    prev=t
                                next_draw+=100
                                if next_draw<now: next_draw=now+100
                            if now>=next_cpu:
                                cpu.sample(now)
                                next_cpu=now+250
                            st=power.read()
                            if states and states[-1]==3 and st==0:wakes.append(round(now-start))
                            states.append(st)
                            time.sleep(max(.002,min(.018,(next_batch-ms())/1000,(next_draw-ms())/1000)))
                    finally:
                        relay.delivery(False)
                if epoch==1:time.sleep(.24)
        if demo.wait(timeout=4):raise RuntimeError('D3DProbe failed')
    ab.write_csv(folder/'readings.csv','epoch,from_connect,from_start,age,fps,low,red',rows)
    def first(e,i):return next((round(r[1]) for r in rows if r[0]==e and r[i]>0),None)
    summary=dict(first_fps_ms=[first(i,4) for i in [1,2]],first_low_ms=[first(i,5) for i in [1,2]],
                 updates=len(rows),low_updates=sum(r[5]>0 for r in rows),red=sum(r[6] for r in rows),
                 wakes_ms=wakes,d0_pct=round(states.count(0)*100/len(states),3),power_samples=len(states),
                 fv_observations=sum(n>0 for _,n,_ in cpu.fv),service_pct=cpu.percentage(cpu.service_pids,start+3000))
    print(folder,summary,flush=True)
    (folder/'summary.json').write_text(json.dumps(summary,indent=2))
    return int(not all(summary['first_low_ms']) or not summary['red'])

if __name__=='__main__':
    sys.exit(run())
