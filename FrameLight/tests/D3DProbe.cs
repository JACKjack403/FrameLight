// Independent D3D11 target for compare_overlay.py. This never opens a game or an
// adapter by name. Clear one small default-adapter backbuffer per scheduled frame.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

internal static class D3DProbe
{
    [StructLayout(LayoutKind.Sequential)]
    private struct ChainDesc
    {
        public uint width, height, numerator, denominator, format, scanline, scaling;
        public uint samples, quality, usage, buffers;
        public IntPtr window;
        public uint windowed, effect, flags;
    }

    [DllImport("d3d11.dll")]
    private static extern int D3D11CreateDeviceAndSwapChain(
        IntPtr adapter, uint driver, IntPtr module, uint flags, IntPtr levels, uint count,
        uint sdk, ref ChainDesc desc, out IntPtr chain, out IntPtr device,
        out uint level, out IntPtr context);
    private delegate int Buffer(IntPtr chain, uint index, ref Guid iid, out IntPtr texture);
    private delegate int View(IntPtr device, IntPtr texture, IntPtr desc, out IntPtr target);
    private delegate void Clear(IntPtr context, IntPtr target, [In] float[] rgba);
    private delegate int Present(IntPtr chain, uint sync, uint flags);

    private static T Slot<T>(IntPtr instance, int index) where T : class
    {
        var method = Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), index * IntPtr.Size);
        return (T)(object)Marshal.GetDelegateForFunctionPointer(method, typeof(T));
    }

    // Local, one-shot high-resolution timer. No spinning or system timer change.
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateWaitableTimerExW(IntPtr sa, IntPtr name, uint flags, uint access);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetWaitableTimer(IntPtr handle, ref long due, int period,
        IntPtr callback, IntPtr arg, bool resume);
    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(IntPtr handle, uint timeout);
    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    private static double Now()
    {
        return Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;
    }

    private static int Run(Form form, string output, int seconds, bool headless)
    {
        const int width = 720, height = 400;
        form.ClientSize = new Size(width, height);
        form.FormBorderStyle = FormBorderStyle.FixedSingle;
        form.MaximizeBox = false;
        form.StartPosition = FormStartPosition.CenterScreen;
        form.Text = "FrameLight  ·  Direct3D 11  ·  60 → 24 → 60 FPS";
        form.BackColor = Color.FromArgb(24, 30, 40);
        if (!headless) {
            form.Show();
            form.Activate();
        }
        Application.DoEvents();

        IntPtr chain = IntPtr.Zero, device = IntPtr.Zero, context = IntPtr.Zero;
        IntPtr texture = IntPtr.Zero, target = IntPtr.Zero;
        IntPtr timer = CreateWaitableTimerExW(IntPtr.Zero, IntPtr.Zero, 2, 0x100002);
        if (timer == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
        try
        {
            var desc = new ChainDesc {
                width = width, height = height, format = 28, denominator = 1,
                samples = 1, usage = 32, buffers = 2, window = form.Handle,
                windowed = 1, effect = 4  // flip discard
            };
            uint level;
            Marshal.ThrowExceptionForHR(D3D11CreateDeviceAndSwapChain(
                IntPtr.Zero, 1, IntPtr.Zero, 0, IntPtr.Zero, 0, 7, ref desc,
                out chain, out device, out level, out context));
            var iid = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");  // ID3D11Texture2D
            Marshal.ThrowExceptionForHR(Slot<Buffer>(chain, 9)(chain, 0, ref iid, out texture));
            Marshal.ThrowExceptionForHR(Slot<View>(device, 9)(device, texture, IntPtr.Zero, out target));
            var clear = Slot<Clear>(context, 50);
            var present = Slot<Present>(chain, 8);
            float[] color = {0.09f, 0.13f, 0.18f, 1f};
            var csv = new StringBuilder("qpc_ms,elapsed_ms,target_fps,present_result\n");
            var start = Now();
            var next = start;
            File.WriteAllText(output + ".ready", start.ToString("F4", CultureInfo.InvariantCulture));
            while (true)
            {
                Application.DoEvents();
                if (form.IsDisposed) return 2;
                var remaining = next - Now();
                if (remaining > 0)
                {
                    long due = -Math.Max(1L, (long)(remaining * 10000));
                    if (!SetWaitableTimer(timer, ref due, 0, IntPtr.Zero, IntPtr.Zero, false)
                        || WaitForSingleObject(timer, 1000) != 0)
                        throw new System.ComponentModel.Win32Exception();
                }
                var elapsed = Now() - start;
                if (elapsed >= seconds * 1000) break;
                int fps = elapsed >= 13000 && elapsed < 16000 ? 24 : 60;
                color[1] = 0.13f + 0.02f * (float)Math.Sin(elapsed / 2500);
                clear(context, target, color);
                double at = Now();
                int hr = present(chain, 0, 0);
                Marshal.ThrowExceptionForHR(hr);
                csv.AppendFormat(CultureInfo.InvariantCulture, "{0:F4},{1:F4},{2},{3}\n",
                    at, at - start, fps, hr);
                // A late wakeup must not produce a burst of catch-up presents.
                next = Math.Max(next, at - 1.5) + 1000.0 / fps;
            }
            File.WriteAllText(output, csv.ToString());
            return 0;
        }
        finally
        {
            foreach (var pointer in new[] {target, texture, context, chain, device})
                if (pointer != IntPtr.Zero) Marshal.Release(pointer);
            CloseHandle(timer);
        }
    }

    [STAThread]
    public static int Main(string[] args)
    {
        int seconds;
        bool headless = args.Length == 3 && args[2]=="--headless";
        if ((!headless && args.Length != 2) || !int.TryParse(args[1], out seconds)
            || seconds < 22 || seconds > 300) return 1;
        try
        {
            using (var form = new Form()) return Run(form, args[0], seconds, headless);
        }
        catch (Exception ex)
        {
            File.WriteAllText(args[0] + ".error", ex.ToString());
            return 3;
        }
    }
}
