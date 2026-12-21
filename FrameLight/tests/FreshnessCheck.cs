// Compile with Channel.cs. No game, graphics device, or service required.
using System;
using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Threading;

namespace FrameLight {
    static class FreshnessCheck {
        static int Main() {
            int pid=Process.GetCurrentProcess().Id;
            using(var file=MemoryMappedFile.CreateOrOpen(@"Local\FrameLight.v1."+pid,512))
            using(var page=file.CreateViewAccessor(0,512)) {
                page.Write(508,pid); // Simulate a recorder already owning this PID.
                using(var c=new Channel(pid,false,25)) {
                    page.Write(28,page.ReadInt32(0));
                    page.Write(32,pid);
                    page.Write(36,1);
                    page.Write(40,Channel.Now);
                    page.Write(48,Channel.Now);
                    page.Write(56,60);
                    page.Write(60,58);
                    page.Write(68,1);
                    page.Write(508,0);
                    c.OnSignal();
                    if(c.Read(25).Fps!=60 || c.Stale) return 1;
                    Thread.Sleep(1050);
                    page.Write(40,Channel.Now);
                    if(c.Read(25)!=null || !c.Stale || c.NextCheck!=200) return 2;
                    page.Write(48,Channel.Now);
                    if(c.Read(25).Fps!=60 || c.Stale || c.NextCheck!=1000) return 3;
                    page.Write(36,2);
                    page.Write(48,page.ReadDouble(8));
                    if(c.Read(25).Low!=58 || c.Stale || c.NextCheck!=200) return 4;
                }
            }
            Console.WriteLine("Fresh, stale, recovered and shared-recorder snapshots OK");
            return 0;
        }
    }
}
