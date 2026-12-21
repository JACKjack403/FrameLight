using System;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace FrameLight {
    internal sealed class Frame {
        public double Time;
        public int Worker, Fps, Low, Source;
        public bool Red;
    }

    // A shared page for this particular foreground PID. No disk tailing,
    // per-frame IPC, pipe backlog, or dependency of the recorder on this UI.
    internal sealed class Channel : IDisposable {
        public const int DisplayInterval=200;
        const int HealthInterval=1000;
        readonly MemoryMappedFile file;
        readonly MemoryMappedViewAccessor v;
        readonly EventWaitHandle changed, stop;
        readonly RegisteredWaitHandle listener;
        int queued;
        bool signalled;
        public int NextCheck {
            get {
                // The optional v3 writer and older readers do not send events.
                if(!signalled || Stale || v.ReadInt32(508)!=0 || v.ReadInt32(36)!=1) return DisplayInterval;
                double remaining=redUntil-Now;
                return remaining>0 && remaining<HealthInterval ? (int)Math.Ceiling(remaining) : HealthInterval;
            }
        }
        readonly int id, pid;
        readonly double start;
        Process owned;
        double launchAt, redUntil, lastGood;
        public bool Delayed {get{return Now-lastGood>12000;}}
        int launches;
        bool oldRed;
        Frame current;
        bool received;
        public bool Stale {get; private set;}
        public bool WarmingUp {get{return !received && Error==null && Now-start<4000;}}
        public string Error {get; private set;}
        public static double Now {get{return Stopwatch.GetTimestamp()*(1000.0/Stopwatch.Frequency);}}
        public Channel(int gamePid, bool v3, int drop, int fpsMs=1000, int lowMs=5000,
                       Action<Channel> notify=null) {
            pid=gamePid;
            string name=@"Local\FrameLight.v1."+pid;
            file=MemoryMappedFile.CreateOrOpen(name,512);
            v=file.CreateViewAccessor(0,512);
            id=BitConverter.ToInt32(Guid.NewGuid().ToByteArray(),0)&Int32.MaxValue;
            if(id==0) id=1;
            string session=name+"."+id;
            stop=new EventWaitHandle(false,EventResetMode.ManualReset,session+".stop");
            if(notify!=null) {
                changed=new EventWaitHandle(false,EventResetMode.AutoReset,session+".changed");
                listener=ThreadPool.RegisterWaitForSingleObject(changed,delegate {
                    if(Interlocked.Exchange(ref queued,1)==0) notify(this);
                },null,Timeout.Infinite,false);
            }
            lastGood=start=Now;
            // Two unsigned millisecond windows in the spare word before recorder.
            v.Write(504,fpsMs | (lowMs<<16));
            v.Write(4,drop); v.Write(8,start); v.Write(16,start);
            Thread.MemoryBarrier();
            v.Write(0,id);
            launchAt=start+(v.ReadInt32(508)!=0 || (v3 && RecorderLikely()) ? 3400 : 0);
            if(launchAt==start) Spawn();
        }
        public void OnSignal() {
            Interlocked.Exchange(ref queued,0);
            signalled=true;
        }
        bool RecorderLikely() {
            if(SystemInformation.PowerStatus.PowerLineStatus!=PowerLineStatus.Online ||
               !File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                        @"GU605-GameAssist\recording.enabled"))) return false;
            Mutex watcher;
            if(!Mutex.TryOpenExisting(@"Local\GU605CM_GameAssist_20261217",out watcher)) return false;
            watcher.Dispose();
            return true;
        }
        void Spawn() {
            if (launches>=2) {Error="采帧进程已退出，请切回游戏重试";return;}
            if(owned!=null && !owned.HasExited) return;
            if(owned!=null) owned.Dispose();
            owned=null;
            ++launches;
            launchAt=Now+5000;
            try {
                string here=AppDomain.CurrentDomain.BaseDirectory;
                string reader=Path.Combine(here,"FrameLightReader.exe");
                if(!File.Exists(reader)) throw new IOException("未找到 FrameLightReader.exe");
                ProcessStartInfo psi = new ProcessStartInfo(reader,pid+" "+id) {
                    UseShellExecute=false, CreateNoWindow=true, WorkingDirectory=here
                };
                owned=Process.Start(psi);
            } catch(Exception e) { Error=e.Message; }
        }
        public Frame Read(int threshold) {
            double now=Now;
            v.Write(4,threshold); v.Write(16,now);
            int seq=v.ReadInt32(24);
            if((seq&1)!=0 && now-v.ReadDouble(40)<4000) return current;
            Thread.MemoryBarrier();
            int session=v.ReadInt32(28), worker=v.ReadInt32(32), kind=v.ReadInt32(36);
            double beat=v.ReadDouble(40), time=v.ReadDouble(48);
            int fps=v.ReadInt32(56), low=v.ReadInt32(60), alert=v.ReadInt32(64), state=v.ReadInt32(68);
            string failure=null;
            if(state<0 && session==id) {
                byte[] data=new byte[431]; v.ReadArray<byte>(72,data,0,data.Length);
                failure=Encoding.UTF8.GetString(data).Split('\0')[0];
            }
            Thread.MemoryBarrier();
            if(seq!=v.ReadInt32(24)) return current;
            Stale=false;
            if(failure!=null) { Error=failure; return current=null; }
            if(session!=id || state==0 || now-beat>3700) {
                if(now>=launchAt && Error==null) Spawn();
                return current=null;
            }
            Error=null;
            if(time<=0 || time<start || now-time>4800 || fps<1) {
                oldRed=false; redUntil=0;
                return current=null;
            }
            // The reader can still be alive while the service has no new frames.
            // Match staleMs in main.cpp. Keep the v3 recorder's cadence intact.
            if(kind==1 && now-time>=1000) {
                Stale=true;
                return current=null;
            }
            received=true;
            lastGood=now;
            bool red=threshold!=0 && alert==1;
            if(red && !oldRed) redUntil=now+2000;
            oldRed=red;
            // A snapshot is consumed synchronously on the UI thread.
            if(current==null) current=new Frame();
            current.Time=time; current.Worker=worker; current.Fps=fps;
            current.Low=low; current.Source=kind;
            current.Red=threshold!=0 && (red || now<redUntil);
            return current;
        }
        public void Dispose() {Close(true);}
        public void Close(bool wait) {
            if(v.ReadInt32(0)==id) v.Write(0,0);
            stop.Set();
            if(listener!=null) listener.Unregister(null);
            if(changed!=null) changed.Dispose();
            stop.Dispose();
            v.Dispose(); file.Dispose();
            if(owned!=null) {
                Process p=owned;
                // Allow normal PM cleanup and only ever reap our own child.
                WaitCallback release=delegate {
                    try {if(!p.WaitForExit(3500)) p.Kill();}catch{} finally {p.Dispose();}
                };
                if(wait)release(null);else ThreadPool.QueueUserWorkItem(release);
            }
        }
    }
}
