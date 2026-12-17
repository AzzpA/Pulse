using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using LightTask;

internal static class ReaderChecks
{
    static void Must(bool value, string label)
    {
        if (!value) throw new Exception(label + " FAILED");
        Console.WriteLine("PASS " + label);
    }

    static void Test(SystemReader reader)
    {
        var stamp = Stopwatch.StartNew();
        Sample s = reader.Read();
        var warm = stamp.Elapsed.TotalMilliseconds;
        TaskRow row = s.Rows[ProcessOps.Self];
        using (var me = Process.GetCurrentProcess())
        {
            Console.WriteLine("Initial {0:F1} ms; {1} processes, {2} windowed, {3} threads; {4:F1} GiB memory, {5:F1}% used",
                warm, s.Rows.Count, s.Apps, s.Threads, s.TotalMemory / 1073741824d, s.Memory);
            Must(row.Name == me.ProcessName + ".exe", "image name");
            Must(row.Start == me.StartTime.ToFileTimeUtc(), "creation time");
            Must(row.Session == me.SessionId, "session");
            Must(ProcessOps.PathOf(row) == me.MainModule.FileName, "executable path");
            Must(ProcessOps.Restriction(row) != null, "self protected");
            Must(ProcessOps.Restriction(s.Rows[4]) != null, "kernel protected");
            Must(row.Working > 0 && Math.Abs(me.WorkingSet64-row.Working) < 8*1024*1024, "working set");
            Must(row.Private > 0 && Math.Abs(me.PrivateMemorySize64 - row.Private) < 8*1024*1024, "private bytes");
            Must(row.Threads > 0 && row.Handles > 0, "thread and handle counts");
            Must(s.Cpu == -1 && s.Read == -1 && row.Cpu == -1, "no fabricated first-sample rates");
            using (var f = new FileStream(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "io.tmp"),
                FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 8192, FileOptions.DeleteOnClose))
            {
                byte[] data = new byte[1024 * 1024];
                f.Write(data,0,data.Length);
                f.Position = 0;
                f.Read(data,0,data.Length);
            }
            var burn = Stopwatch.StartNew();
            while (burn.ElapsedMilliseconds < 380) Thread.SpinWait(400);
            s = reader.Read();
            TaskRow two = s.Rows[me.Id];
            Console.WriteLine("System CPU {0:F1}%  This process {1:F2}%  read {2}  written {3}", s.Cpu, two.Cpu, two.BytesRead-row.BytesRead,two.BytesWritten-row.BytesWritten);
            Must(s.Cpu >= 0 && s.Cpu <= 100 && two.Cpu > 0 && two.Cpu <= 100, "CPU counters");
            Must(two.BytesRead-row.BytesRead >= 1024*1024 && two.BytesWritten-row.BytesWritten >= 1024*1024, "I/O counters");
            Must(two.Working > 0 && two.Read > 0 && two.Write > 0 && two.SameAs(row), "derived deltas");
            var reused = new TaskRow { Pid=row.Pid, Start=row.Start + 1 };
            reused.Diff(two,1,1);
            Must(reused.Cpu < 0 && reused.Read < 0, "PID reuse resets rates");
            var times = new double[30];
            for (int i=0;i<times.Length;i++)
            {
                stamp.Restart();
                reader.Read();
                times[i] = stamp.Elapsed.TotalMilliseconds;
                Thread.Sleep(15);
            }
            Array.Sort(times);
            Console.WriteLine("30 full samples, median {0:F2} ms, p95 {1:F2} ms", times[15], times[28]);
            reader.Reset();
            Must(reader.Read().Cpu == -1, "reset on resume");
            var info = new ProcessStartInfo(me.MainModule.FileName,"--sleeper") { UseShellExecute = false, CreateNoWindow = true };
            using (var child = Process.Start(info))
            {
                var target = reader.Read().Rows[child.Id];
                Must(target.Parent == me.Id && target.Name == row.Name && target.Start == child.StartTime.ToFileTimeUtc(), "own disposable test child");
                Must(ProcessOps.Restriction(target) == null, "test child allowed");
                var expired = new TaskRow { Name=target.Name, Pid=target.Pid, Session=target.Session, Start=target.Start-1 };
                bool failed = false;
                try { ProcessOps.End(expired); } catch (InvalidOperationException) { failed = true; }
                Must(failed && !child.HasExited, "stale identity rejected before termination");
                ProcessOps.End(target);
                Must(child.WaitForExit(2500) && child.ExitCode == 1, "terminate verified test child only");
            }
        }
    }

    static int Main(string[] args)
    {
        if (args.Length==1 && args[0]=="--sleeper") { Thread.Sleep(8000); return 0; }
        try { using (var reader = new SystemReader()) Test(reader); return 0; }
        catch (Exception ex) { Console.Error.WriteLine(ex.ToString()); return 1; }
    }
}
