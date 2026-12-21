// Compile with Channel.cs beside the test-only reader and D3DProbe.exe.
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace FrameLight {
    internal static class CadenceCheck {
        static int Main() {
            string here=AppDomain.CurrentDomain.BaseDirectory;
            string csv=Path.Combine(here,Guid.NewGuid().ToString("N")+".csv");
            using(var target=Process.Start(new ProcessStartInfo(Path.Combine(here,"D3DProbe.exe"),
                     "\""+csv+"\" 24 --headless"){UseShellExecute=false}))
            using(var changed=new AutoResetEvent(false)) {
                double start=Channel.Now;
                while(!File.Exists(csv+".ready") && Channel.Now-start<4000 && !target.HasExited)
                    Thread.Sleep(30);
                if(!File.Exists(csv+".ready")) return 2;
                start=Channel.Now;
                int signals=0, checks=0;
                bool low=false,red=false,stable=false,recovered=false,watchdog=false;
                var channel=new Channel(target.Id,false,25,250,1000,delegate {changed.Set();});
                try {
                    while(Channel.Now-start<22000 && !target.HasExited) {
                        bool signal=changed.WaitOne(channel.NextCheck);
                        if(signal) {channel.OnSignal(); signals++;}
                        else checks++;
                        var frame=channel.Read(25);
                        if(channel.Error!=null) {Console.WriteLine(channel.Error); return 3;}
                        watchdog|=channel.NextCheck==1000;
                        if(frame==null) continue;
                        low|=frame.Low>0;
                        stable|=frame.Fps>=55;
                        red|=frame.Red;
                        recovered|=red && !frame.Red && frame.Fps>=55;
                        Console.WriteLine("{0:F0} ms {1} fps={2} low={3} red={4}",
                            Channel.Now-start,signal?"signal":"timer",frame.Fps,frame.Low,frame.Red);
                    }
                } finally {
                    double end=Channel.Now;
                    channel.Dispose();
                    Console.WriteLine("close_ms={0:F1}",Channel.Now-end);
                }
                Console.WriteLine("signals={0} checks={1} watchdog={2} fps={3} low={4} alert={5} recovery={6}",
                    signals,checks,watchdog,stable,low,red,recovered);
                if(!target.WaitForExit(5000) || target.ExitCode!=0) return 4;
                return signals>1 && watchdog && stable && low && red && recovered ? 0 : 5;
            }
        }
    }
}
