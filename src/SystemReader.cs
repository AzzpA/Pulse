using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace LightTask
{
    internal sealed class TaskRow
    {
        public int Pid, Parent, Session, Threads, Handles;
        public long Start, Working, Private, CpuTicks, BytesRead, BytesWritten;
        public double Cpu = -1, Read = -1, Write = -1;
        public string Name, Title = "";
        public IntPtr Window;
        public bool Hung;
        // Summaries live only in the UI model. Never mutate a sampled row.
        public List<TaskRow> Members { get; set; }
        public bool IsGroup { get { return Members!=null; } }
        public bool HasWindow { get { return Window != IntPtr.Zero; } }

        public bool SameAs(TaskRow b)
        {
            if (b==null || IsGroup!=b.IsGroup) return false;
            return IsGroup ? string.Equals(Name,b.Name,StringComparison.OrdinalIgnoreCase) : Pid==b.Pid && Start==b.Start;
        }

        public void Diff(TaskRow before, long cpuTotal, double seconds)
        {
            if (!SameAs(before) || seconds <= 0) return;
            if (cpuTotal > 0 && CpuTicks >= before.CpuTicks)
                Cpu = Math.Min(100, 100.0 * (CpuTicks - before.CpuTicks) / cpuTotal);
            if (BytesRead >= before.BytesRead) Read = (BytesRead - before.BytesRead) / seconds;
            if (BytesWritten >= before.BytesWritten) Write = (BytesWritten - before.BytesWritten) / seconds;
        }
    }

    internal sealed class Sample
    {
        public readonly Dictionary<int,TaskRow> Rows = new Dictionary<int,TaskRow>(512);
        public DateTime When;
        public long TotalMemory, FreeMemory, Time, CpuTime, IdleTime;
        public int Threads, Apps, Hung;
        public double Cpu = -1, Read = -1, Write = -1;
        public double Memory { get { return TotalMemory <= 0 ? -1 : 100d * (TotalMemory - FreeMemory) / TotalMemory; } }
    }

    // One reusable buffer for the complete system. All native strings are copied
    // before the next query. No process handles are needed for the sample itself.
    internal sealed class SystemReader : IDisposable
    {
        [DllImport("ntdll.dll")]
        private static extern int NtQuerySystemInformation(int kind, IntPtr data, int length, out int used);
        [DllImport("kernel32.dll",SetLastError=true)]
        private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryInfo
        {
            public uint Size, Load;
            public long Total, Available, Page, PageFree, Virtual, VirtualFree, Extended;
        }
        [DllImport("kernel32.dll",SetLastError=true)]
        private static extern bool GlobalMemoryStatusEx(ref MemoryInfo memory);
        private delegate bool WindowCallback(IntPtr window, IntPtr state);
        [DllImport("user32.dll")] private static extern bool EnumWindows(WindowCallback cb, IntPtr state);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] private static extern bool IsHungAppWindow(IntPtr window);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr window, StringBuilder title, int count);
        [DllImport("user32.dll", EntryPoint="GetWindowLongW")]
        private static extern int WindowLong(IntPtr window, int field);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
        [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);

        private int size;
        private IntPtr buffer;
        private Sample previous;
        private readonly StringBuilder caption = new StringBuilder(512);
        private readonly WindowCallback windowCallback;
        private Sample incoming;
        public SystemReader()
        {
            if (IntPtr.Size != 8) throw new PlatformNotSupportedException("需要 64 位 Windows");
            windowCallback = ReadWindow;
        }

        public void Reset() { previous = null; }

        private int FillBuffer()
        {
            if (buffer == IntPtr.Zero) Allocate(1024 * 1024);
            while (true)
            {
                int used;
                int status = NtQuerySystemInformation(5, buffer, size, out used);
                if (status == 0 && used > 0 && used <= size) return used;
                if (status != unchecked((int)0xc0000004) && status != unchecked((int)0xc0000023))
                    throw new InvalidOperationException("进程采样失败 0x" + status.ToString("X8"));
                Allocate(checked(Math.Max(size * 2, used + 256 * 1024)));
            }
        }

        private void Allocate(int capacity)
        {
            if (capacity > 128 * 1024 * 1024) throw new InvalidOperationException("进程数据过大");
            IntPtr block = Marshal.AllocHGlobal(capacity);
            if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
            buffer = block;
            size = capacity;
        }

        public Sample Read()
        {
            var s = new Sample();
            int used = FillBuffer();
            s.Time = Stopwatch.GetTimestamp();
            s.When = DateTime.Now;
            long kernel, user;
            if (!GetSystemTimes(out s.IdleTime, out kernel, out user))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            s.CpuTime = kernel + user;
            var memory = new MemoryInfo { Size = (uint)Marshal.SizeOf(typeof(MemoryInfo)) };
            if (!GlobalMemoryStatusEx(ref memory)) throw new Win32Exception(Marshal.GetLastWin32Error());
            s.TotalMemory = memory.Total;
            s.FreeMemory = memory.Available;
            long total = 0;
            double seconds = 0;
            if (previous != null)
            {
                seconds = (s.Time - previous.Time) / (double)Stopwatch.Frequency;
                total = s.CpuTime - previous.CpuTime;
                if (total > 0)
                    s.Cpu = Math.Min(100, Math.Max(0, 100d * (total - (s.IdleTime - previous.IdleTime)) / total));
            }

            // SYSTEM_PROCESS_INFORMATION on Windows x64. NextEntryOffset includes
            // the variable-length thread records and image name. PID 0 is idle.
            for (int offset = 0; ; )
            {
                if (used - offset < 256) throw new InvalidOperationException("系统进程记录不完整");
                IntPtr p = IntPtr.Add(buffer, offset);
                int next = Marshal.ReadInt32(p);
                if (next != 0 && (next < 256 || next > used - offset))
                    throw new InvalidOperationException("无法识别进程数据格式");
                int pid = Marshal.ReadInt32(p, 80);
                if (pid > 0)
                {
                    var r = new TaskRow {
                        Pid = pid, Threads = Marshal.ReadInt32(p, 4),
                        Start = Marshal.ReadInt64(p, 32),
                        CpuTicks = Marshal.ReadInt64(p, 40) + Marshal.ReadInt64(p, 48),
                        Parent = Marshal.ReadInt32(p, 88), Handles = Marshal.ReadInt32(p, 96),
                        Session = Marshal.ReadInt32(p, 100), Working = Marshal.ReadInt64(p, 144),
                        Private = Marshal.ReadInt64(p, 200), BytesRead = Marshal.ReadInt64(p, 232),
                        BytesWritten = Marshal.ReadInt64(p, 240)
                    };
                    IntPtr name = Marshal.ReadIntPtr(p, 64);
                    int bytes = (ushort)Marshal.ReadInt16(p, 56);
                    if (bytes > 0 && (bytes & 1) == 0 && name.ToInt64() >= p.ToInt64()
                        && name.ToInt64() <= buffer.ToInt64() + (next == 0 ? used : offset + next) - bytes)
                        r.Name = Marshal.PtrToStringUni(name, bytes / 2);
                    if (string.IsNullOrEmpty(r.Name)) r.Name = pid == 4 ? "System" : "PID " + pid;
                    TaskRow old;
                    if (previous != null && previous.Rows.TryGetValue(pid, out old))
                    {
                        r.Diff(old, total, seconds);
                        if (r.Read >= 0) s.Read = Math.Max(0, s.Read) + r.Read;
                        if (r.Write >= 0) s.Write = Math.Max(0, s.Write) + r.Write;
                    }
                    s.Rows.Add(pid, r);
                    s.Threads += r.Threads;
                }
                if (next == 0) break;
                offset += next;
            }
            // Only the interactive desktop. Never send messages to a window
            // belonging to our own UI thread from the worker.
            incoming = s;
            try { EnumWindows(windowCallback, IntPtr.Zero); }
            finally { incoming = null; }
            foreach (TaskRow r in s.Rows.Values)
            {
                if (r.HasWindow) s.Apps++;
                if (r.Hung) s.Hung++;
            }
            previous = s;
            return s;
        }

        private bool ReadWindow(IntPtr hwnd, IntPtr state)
        {
            if (!IsWindowVisible(hwnd)) return true;
            int pid;
            GetWindowThreadProcessId(hwnd, out pid);
            TaskRow r;
            if (!incoming.Rows.TryGetValue(pid, out r) || r.Hung) return true;
            int exStyle = WindowLong(hwnd, -20);
            if ((exStyle & 0x80) != 0 && (exStyle & 0x40000) == 0) return true;
            int cloaked;
            if (DwmGetWindowAttribute(hwnd, 14, out cloaked, 4) == 0 && cloaked != 0) return true;
            bool self = pid == ProcessOps.Self;
            bool hung = !self && IsHungAppWindow(hwnd);
            if (r.HasWindow && !hung) return true;
            string title;
            if (self) title = "Pulse";
            else
            {
                if (GetWindowText(hwnd, caption, caption.Capacity) <= 0) return true;
                title = caption.ToString().Trim();
                if (title.Length == 0) return true;
            }
            r.Window = hwnd;
            r.Hung = hung;
            r.Title = title;
            return true;
        }

        public void Dispose() { ReleaseSnapshot(); }
        public void ReleaseSnapshot()
        {
            previous=incoming=null;
            if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
            buffer = IntPtr.Zero;
        }
    }
}
