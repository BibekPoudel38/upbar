using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

// Live system numbers for the bar's chips: network speed, CPU, GPU and RAM use. One background sample every
// 2 seconds, only while a chip that needs it is switched on; Changed is raised on a pool thread.
static class Meters
{
    [StructLayout(LayoutKind.Sequential)] struct FILETIME { public uint lo, hi; public ulong V { get { return ((ulong)hi << 32) | lo; } } }
    [StructLayout(LayoutKind.Sequential)] class MEMSTATUS { public int len = 64, load; public ulong total, avail, pageTotal, pageAvail, virtTotal, virtAvail, extAvail; }
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx([In, Out] MEMSTATUS m);

    public static double Down, Up;          // bytes per second
    public static int Cpu = -1, Gpu = -1, Ram = -1; // percent; -1 until known (GPU stays -1 when Windows has no GPU counters)
    public static event Action Changed;

    static System.Threading.Timer timer;
    static bool net, usage;
    static long lastRx = -1, lastTx, lastNetTick;
    static ulong lastIdle, lastBusy;
    static bool gpuMissing;

    public static void Enable(bool network, bool use)
    {
        net = network; usage = use;
        bool on = net || usage;
        if (on && timer == null) timer = new System.Threading.Timer(_ => Sample(), null, 0, 2000);
        else if (!on && timer != null) { timer.Dispose(); timer = null; lastRx = -1; Cpu = Gpu = Ram = -1; Down = Up = 0; }
    }

    static void Sample()
    {
        try
        {
            if (net) SampleNet();
            if (usage) { SampleCpu(); SampleRam(); if (!gpuMissing) SampleGpu(); }
        }
        catch (Exception) { } // a counter that vanishes mid-read: try again next tick
        var c = Changed; if (c != null) c();
    }

    static void SampleNet()
    {
        long rx = 0, tx = 0;
        foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType == NetworkInterfaceType.Loopback || n.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
            var s = n.GetIPStatistics();
            rx += s.BytesReceived; tx += s.BytesSent;
        }
        long now = Environment.TickCount;
        if (lastRx >= 0 && now > lastNetTick)
        {
            double sec = (now - lastNetTick) / 1000.0;
            Down = Math.Max(0, (rx - lastRx) / sec); Up = Math.Max(0, (tx - lastTx) / sec);
        }
        lastRx = rx; lastTx = tx; lastNetTick = now;
    }

    static void SampleCpu()
    {
        FILETIME idle, kernel, user;
        if (!GetSystemTimes(out idle, out kernel, out user)) return;
        ulong busy = kernel.V + user.V; // kernel time includes idle time
        if (lastBusy != 0 && busy > lastBusy) Cpu = CpuPercent(idle.V - lastIdle, busy - lastBusy);
        lastIdle = idle.V; lastBusy = busy;
    }

    // Share of the elapsed (kernel + user) time that was not idle.
    public static int CpuPercent(ulong idleDelta, ulong totalDelta)
    {
        if (totalDelta == 0) return 0;
        return (int)Math.Round(100.0 * Math.Max(0, Math.Min(1, 1 - (double)idleDelta / totalDelta)));
    }

    static void SampleRam()
    {
        var m = new MEMSTATUS();
        if (GlobalMemoryStatusEx(m)) Ram = m.load;
    }

    // Like Task Manager: per engine type (3D, Copy, VideoDecode...), add up every process's share, and show the busiest type.
    // Through PDH with one wildcard counter: ~2 ms. (.NET's PerformanceCounterCategory.ReadCategory reads every counter
    // of all ~800 instances and took a full second.)
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhOpenQuery(string src, IntPtr user, out IntPtr q);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhAddEnglishCounter(IntPtr q, string path, IntPtr user, out IntPtr c);
    [DllImport("pdh.dll")] static extern int PdhCollectQueryData(IntPtr q);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhGetFormattedCounterArray(IntPtr c, uint fmt, ref uint size, out uint count, IntPtr buf);
    static IntPtr gpuQuery, gpuCounter;

    static void SampleGpu()
    {
        if (gpuQuery == IntPtr.Zero)
        {
            if (PdhOpenQuery(null, IntPtr.Zero, out gpuQuery) != 0 || PdhAddEnglishCounter(gpuQuery, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out gpuCounter) != 0) { gpuMissing = true; return; }
            PdhCollectQueryData(gpuQuery); // a rate needs two samples: the first one is the baseline
            return;
        }
        if (PdhCollectQueryData(gpuQuery) != 0) return;
        uint size = 0, count;
        PdhGetFormattedCounterArray(gpuCounter, 0x200, ref size, out count, IntPtr.Zero); // PDH_FMT_DOUBLE; asks for the size
        if (size == 0) return;
        IntPtr buf = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArray(gpuCounter, 0x200, ref size, out count, buf) != 0) return;
            var byType = new Dictionary<string, double>();
            int stride = IntPtr.Size + 16; // PDH_FMT_COUNTERVALUE_ITEM: name pointer, then status (padded to 8) and the double
            for (int i = 0; i < count; i++)
            {
                IntPtr item = buf + i * stride;
                string name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(item));
                if (Marshal.ReadInt32(item + IntPtr.Size) != 0 || name == null) continue; // PDH_CSTATUS_VALID_DATA is 0
                double v = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item + IntPtr.Size + 8));
                int at = name.IndexOf("engtype_", StringComparison.OrdinalIgnoreCase);
                string type = at < 0 ? "" : name.Substring(at);
                double sum; byType.TryGetValue(type, out sum);
                byType[type] = sum + Math.Max(0, v);
            }
            double max = 0;
            foreach (var x in byType.Values) max = Math.Max(max, x);
            Gpu = (int)Math.Round(Math.Min(100, max));
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    // "1.2 MB/s", "340 KB/s", "0 KB/s": short enough for the bar.
    public static string Speed(double bytesPerSec)
    {
        if (bytesPerSec >= 1024 * 1024 * 100) return (bytesPerSec / (1024 * 1024)).ToString("0") + " MB/s";
        if (bytesPerSec >= 1024 * 1024) return (bytesPerSec / (1024 * 1024)).ToString("0.0") + " MB/s";
        return (bytesPerSec / 1024).ToString("0") + " KB/s";
    }
}
