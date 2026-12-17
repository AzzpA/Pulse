using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace LightTask
{
    internal static class ProcessOps
    {
        [DllImport("kernel32.dll")] private static extern int GetCurrentProcessId();
        [DllImport("kernel32.dll", SetLastError=true)] private static extern SafeProcessHandle OpenProcess(uint rights, bool inherit, int pid);
        [DllImport("kernel32.dll", SetLastError=true)] private static extern bool GetProcessTimes(SafeProcessHandle h, out long start, out long exit, out long kernel, out long user);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        private static extern bool QueryFullProcessImageName(SafeProcessHandle h, int flags, StringBuilder path, ref int count);
        [DllImport("kernel32.dll", SetLastError=true)] private static extern bool IsProcessCritical(SafeProcessHandle h, out bool critical);
        [DllImport("kernel32.dll", SetLastError=true)] private static extern bool TerminateProcess(SafeProcessHandle h, uint code);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr window, int cmd);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);

        public static readonly int Self = GetCurrentProcessId();
        public static int TrayPid { get; set; }
        private static readonly int Session = GetSession();
        private static int GetSession() { using (var p = Process.GetCurrentProcess()) return p.SessionId; }
        private static readonly HashSet<string> Keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "System","Registry","Secure System","Memory Compression","smss.exe","csrss.exe",
            "wininit.exe","services.exe","lsass.exe","lsaiso.exe","winlogon.exe","logonui.exe",
            "svchost.exe","dwm.exe","fontdrvhost.exe","sihost.exe","winlogon","explorer.exe"
        };
        public static string Restriction(TaskRow r)
        {
            if (r == null) return "请先选择进程";
            if (r.IsGroup) return "请先展开并选择一个具体进程";
            if (r.Pid == TrayPid && TrayPid>0) return "请右键托盘图标退出 Pulse";
            if (r.Pid == Self) return "请用右上角关闭窗口";
            if (r.Pid <= 4 || r.Start <= 0 || Keep.Contains(r.Name) || r.Session == 0)
                return "系统或桌面进程受保护";
            if (r.Session != Session) return "仅允许结束本会话的进程";
            return null;
        }

        // Check creation time on the very handle being used, including after the
        // confirmation prompt. A recycled PID is never enough to authorize an action.
        private static SafeProcessHandle OpenChecked(TaskRow row, bool forEnd)
        {
            if (row.IsGroup) throw new InvalidOperationException("请选择一个具体进程。");
            var h = OpenProcess(0x1000U | (forEnd ? 1U : 0U), false, row.Pid);
            try
            {
                if (h.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
                long created, exit, kernel, user;
                if (!GetProcessTimes(h, out created, out exit, out kernel, out user))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                if (created != row.Start || exit != 0) throw new InvalidOperationException("原进程已退出或 PID 已被重新使用，请刷新列表。");
                return h;
            }
            catch { h.Dispose(); throw; }
        }

        public static string PathOf(TaskRow row)
        {
            using (var h = OpenChecked(row, false))
            {
                int n = 1024;
                var path = new StringBuilder(n);
                if (!QueryFullProcessImageName(h, 0, path, ref n))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                return path.ToString();
            }
        }

        public static void End(TaskRow row)
        {
            string problem = Restriction(row);
            if (problem != null) throw new InvalidOperationException(problem);
            using (var h = OpenChecked(row, true))
            {
                bool critical;
                if (!IsProcessCritical(h, out critical)) throw new Win32Exception(Marshal.GetLastWin32Error());
                if (critical) throw new InvalidOperationException("Windows 已将该进程标记为关键进程，已阻止操作。");
                if (!TerminateProcess(h, 1)) throw new Win32Exception(Marshal.GetLastWin32Error());
            }
        }

        public static void Switch(TaskRow row)
        {
            using (OpenChecked(row, false))
            {
                int pid;
                if (!row.HasWindow || SystemReader.GetWindowThreadProcessId(row.Window, out pid) == 0 || pid != row.Pid)
                    throw new InvalidOperationException("该窗口已关闭，请刷新列表。");
                if (IsIconic(row.Window)) ShowWindowAsync(row.Window, 9);
                if (!SetForegroundWindow(row.Window)) throw new InvalidOperationException("无法激活该窗口，请从任务栏切换。");
            }
        }
    }
}
