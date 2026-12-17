using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using LightTask;

internal static class TrayChecks
{
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindow(string cls,string name);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr w,out int pid);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr w,int msg,IntPtr wp,IntPtr lp);
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern bool QueryFullProcessImageName(
        IntPtr handle,int flags,System.Text.StringBuilder path,ref int length);
    [StructLayout(LayoutKind.Sequential)] struct IconKey { public int Size; public IntPtr Hwnd; public int Id; public Guid Guid; }
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left,Top,Right,Bottom; }
    [DllImport("shell32.dll")] static extern int Shell_NotifyIconGetRect(ref IconKey key,out Rect rect);
    private delegate bool WindowCallback(IntPtr w,IntPtr state);
    [DllImport("user32.dll")] static extern bool EnumWindows(WindowCallback cb,IntPtr state);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr w);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr w,out Rect bounds);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr w,System.Text.StringBuilder title,int count);
    private static bool ViewMode(Process p,bool panel)
    {
        int id=p.Id;
        int width=0;
        EnumWindows(delegate(IntPtr w,IntPtr state) {
            int pid;
            if(GetWindowThreadProcessId(w,out pid)==0 || pid!=id || !IsWindowVisible(w)) return true;
            var title=new System.Text.StringBuilder(128);
            Rect rect;
            if(GetWindowText(w,title,128)>0 && title.ToString()=="Pulse" && GetWindowRect(w,out rect))
            {
                width=rect.Right-rect.Left;
                if(width>200) return false;
            }
            return true;
        },IntPtr.Zero);
        int cutoff;
        using(var g=System.Drawing.Graphics.FromHwnd(IntPtr.Zero)) cutoff=(int)(650*g.DpiX/96.0);
        return width>200 && (panel ? width<cutoff : width>cutoff);
    }
    private static string file;
    private static IntPtr host;
    private static int hostId;
    private static void Must(bool ok,string label)
    {
        if(!ok) throw new Exception(label+" FAILED");
        Console.WriteLine("PASS "+label);
    }
    private static void WaitFor(Func<bool> ready,string text,int max=3600)
    {
        var sw=Stopwatch.StartNew();
        while(!ready() && sw.ElapsedMilliseconds < max) Thread.Sleep(25);
        Must(ready(),text);
    }
    private static Process Start(string args)
    {
        return Process.Start(new ProcessStartInfo(file,args) {UseShellExecute=true});
    }
    private static bool FindHost()
    {
        host=FindWindow(TrayHost.ClassName,"Pulse 托盘");
        if (host==IntPtr.Zero) return false;
        GetWindowThreadProcessId(host,out hostId);
        using (var p=Process.GetProcessById(hostId))
            if (!string.Equals(p.MainModule.FileName,file,StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Other build is running. Exit that build before testing.");
        return true;
    }
    private static Process FindView()
    {
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(file)))
        {
            // A newly created process may not have a MainModule yet.
            try
            {
                if (p.Id!=hostId)
                {
                    int length=1024;
                    var path=new System.Text.StringBuilder(length);
                    if (QueryFullProcessImageName(p.Handle,0,path,ref length) &&
                        string.Equals(path.ToString(),file,StringComparison.OrdinalIgnoreCase)) return p;
                }
            }
            catch (InvalidOperationException) {}
            catch (System.ComponentModel.Win32Exception) {}
            p.Dispose();
        }
        return null;
    }
    private static bool HasView()
    {
        using (var p=FindView()) return p!=null;
    }
    private static void Dispatch(int message,int param,int value)
    {
        if(!FindHost()) throw new InvalidOperationException("No host");
        AllowSetForegroundWindow(hostId);
        if(!PostMessage(host,message,(IntPtr)param,(IntPtr)value)) throw new Exception("Callback delivery failed");
    }
    private static void Press() { Dispatch(TrayHost.Callback,1,0x201); }
    private static void Toggle() { Dispatch(TrayHost.Callback,1,0x202); }
    private static bool Hidden(Process p) { return !p.HasExited && !ViewMode(p,false) && !ViewMode(p,true); }
    private static bool SameView(Process p)
    {
        using (var current=FindView()) return current!=null && current.Id==p.Id;
    }
    private static void CloseStage()
    {
        if (!FindHost()) return;
        using (var p=Process.GetProcessById(hostId))
        {
            Dispatch(0x10,0,0);
            Must(p.WaitForExit(3000),"test host closed");
        }
        WaitFor(()=>!HasView(),"no staged UI remains");
    }
    private static void Measure(string mode,Process worker,int seconds)
    {
        using (var p=Process.GetProcessById(hostId))
        {
            p.Refresh();
            double cpu=p.TotalProcessorTime.TotalMilliseconds;
            if(worker!=null) {worker.Refresh(); cpu+=worker.TotalProcessorTime.TotalMilliseconds;}
            double hostSum=0,windowSum=0,priv=0;
            int n=seconds*4;
            var sw=Stopwatch.StartNew();
            for(int i=0;i<n;i++)
            {
                Thread.Sleep(250);
                p.Refresh();
                hostSum+=p.WorkingSet64;
                priv+=p.PrivateMemorySize64;
                if (worker!=null)
                {
                    worker.Refresh();
                    if(worker.HasExited) throw new Exception("The panel closed during monitoring.");
                    windowSum+=worker.WorkingSet64;
                    priv+=worker.PrivateMemorySize64;
                }
            }
            sw.Stop();
            cpu=p.TotalProcessorTime.TotalMilliseconds+(worker==null ? 0 : worker.TotalProcessorTime.TotalMilliseconds)-cpu;
            Console.WriteLine("{0}: {1:F2}s, working sets host {2:F2} + window {3:F2} = {4:F2} MiB, combined private commitment {5:F2} MiB, CPU {6:F4}%",
                mode,sw.Elapsed.TotalSeconds,hostSum/n/1048576,windowSum/n/1048576,(hostSum+windowSum)/n/1048576,priv/n/1048576,cpu*100/sw.Elapsed.TotalMilliseconds/Environment.ProcessorCount);
        }
    }
    private static int Main(string[] args)
    {
        try
        {
            bool stopIdle=args.Length==2 && args[0]=="--close-idle-release";
            bool status=args.Length==1 && args[0]=="--status";
            bool both=args.Length==1 && args[0]=="--measure-both";
            bool cleanup=args.Length==2 && args[0]=="--close-test-panel";
            bool live=status || stopIdle || cleanup || both || (args.Length==1 && args[0]=="--measure-release");
            string dir=AppDomain.CurrentDomain.BaseDirectory;
            file=Path.GetFullPath(Path.Combine(dir,live?@"..\Pulse.exe":"Pulse.exe"));
            if (!live && !dir.EndsWith(@"\check\",StringComparison.OrdinalIgnoreCase)) throw new Exception("Run under check only");
            if (!live && args.Length==1 && args[0]=="--close-stage") {CloseStage();return 0;}
            if (stopIdle)
            {
                if (!FindHost()) return 0;
                if (hostId!=int.Parse(args[1]) || HasView()) throw new InvalidOperationException("The measured instance changed or is in use.");
                CloseStage();
                return 0;
            }
            if(cleanup)
            {
                if (!FindHost()) return 0;
                using(var p=FindView())
                {
                    if (p==null) return 0;
                    Must(p.Id==int.Parse(args[1]) && ViewMode(p,true),"only the requested panel is open");
                    Toggle();
                    Must(p.WaitForExit(TrayHost.CacheMilliseconds+3500),"test panel closed");
                }
                return 0;
            }
            if(!FindHost())
            {
                if (status) throw new InvalidOperationException("Release tray not found");
                using(Start("--tray")) {}
            }
            WaitFor(FindHost,"tray exists");
            var key=new IconKey { Size=Marshal.SizeOf(typeof(IconKey)), Hwnd=host, Id=1 };
            Rect rect;
            WaitFor(()=>Shell_NotifyIconGetRect(ref key,out rect)==0,"Explorer has icon");
            if(Shell_NotifyIconGetRect(ref key,out rect)==0) Console.WriteLine("Icon bounds {0},{1} to {2},{3}",rect.Left,rect.Top,rect.Right,rect.Bottom);
            if (status)
            {
                using (var view=FindView())
                {
                    Console.WriteLine("Release tray PID={0}; active list={1}",hostId,view!=null);
                    if (view!=null)
                        Console.WriteLine("View PID={0}, mode={1}",view.Id,ViewMode(view,false) ? "full" : ViewMode(view,true) ? "panel" : "pending");
                }
                return 0;
            }
            if(live && HasView()) throw new InvalidOperationException("Release window in use.");
            if(HasView()) { Toggle(); WaitFor(()=>!HasView(),"initial panel returned to tray",TrayHost.CacheMilliseconds+3500); }
            if (!live)
            {
                Must(TrayHost.UsageTip(72,100,49).Contains("CPU 28%") && TrayHost.UsageTip(72,100,49).Contains("内存 49%"),"tray CPU and memory percentages");
                Must(!TrayHost.UsageTip(0,0,49).Contains("CPU"),"no invented first CPU sample");
                Dispatch(TrayHost.Callback,1,0x200);
                Thread.Sleep(520);
                Must(FindHost() && !HasView(),"tray hover keeps the UI unloaded");
                Press();
                WaitFor(HasView,"pressed icon begins hidden preparation");
                using(var waiting=FindView())
                {
                    Thread.Sleep(650);
                    Must(Hidden(waiting),"no window on button-down alone");
                    Must(waiting.WaitForExit(5500),"cancelled press expires silently");
                }
                int original=hostId;
                using(var other=Start("--tray")) Must(other.WaitForExit(2000) && other.ExitCode==0 && FindHost() && original==hostId,"second launch reuses host");
            }
            if (!live) { Press(); Thread.Sleep(60); }
            var elapsed=Stopwatch.StartNew();
            Toggle();
            WaitFor(HasView,"left-click callback opened panel");
            using(var p=FindView())
            {
                Must(p.WaitForInputIdle(4500),"UI ready");
                WaitFor(()=>ViewMode(p,true),"visible panel width");
                Console.WriteLine("Callback to visible panel {0} ms",elapsed.ElapsedMilliseconds);
                Thread.Sleep(900);
                if(live)
                {
                    Measure("Open",p,9);
                    if (both)
                    {
                        Dispatch(TrayHost.Command,TrayHost.Full,0);
                        WaitFor(()=>ViewMode(p,false),"expand to full");
                        Thread.Sleep(900);
                        Measure("Full",p,9);
                        Dispatch(TrayHost.Command,TrayHost.Panel,0);
                        WaitFor(()=>ViewMode(p,true),"return to panel");
                        Thread.Sleep(230);
                    }
                }
                else
                {
                    for (int i=0;i<3;i++)
                    {
                        Dispatch(TrayHost.Command,TrayHost.Full,0);
                        WaitFor(()=>ViewMode(p,false),"expand to full");
                        Dispatch(TrayHost.Command,TrayHost.Panel,0);
                        WaitFor(()=>ViewMode(p,true),"return to panel");
                        Thread.Sleep(140);
                    }
                }
                Toggle();
                WaitFor(()=>Hidden(p),"second click immediately hides panel");
                if (!live)
                {
                    Press();
                    Toggle();
                    WaitFor(()=>ViewMode(p,true),"rapid reopen displays panel");
                    Must(SameView(p),"rapid reopen reuses same process");
                    Toggle();
                    WaitFor(()=>Hidden(p),"rapid panel dismiss");
                }
                Must(p.WaitForExit(TrayHost.CacheMilliseconds+3500),"idle window automatically released");
            }
            if (!live)
            {
                Dispatch(TrayHost.Command,TrayHost.Full,0);
                WaitFor(HasView,"direct full window opened");
                using (var full=FindView())
                {
                    WaitFor(()=>ViewMode(full,false),"visible direct full window");
                    Dispatch(TrayHost.Command,TrayHost.Panel,0);
                    WaitFor(()=>ViewMode(full,true),"full view switches back to tool window");
                    Dispatch(TrayHost.Command,TrayHost.Full,0);
                    WaitFor(()=>ViewMode(full,false),"tool window can expand again");
                    full.Refresh();
                    IntPtr target=full.MainWindowHandle;
                    int owner;
                    Must(target!=IntPtr.Zero && GetWindowThreadProcessId(target,out owner)!=0 && owner==full.Id &&
                        PostMessage(target,0x112,(IntPtr)0xF020,IntPtr.Zero),"minimize only own test window");
                    Must(full.WaitForExit(3500),"minimize after expansion releases view");
                }
            }
            WaitFor(()=>!HasView(),"only tray resident");
            Measure("Hidden",null,live ? 8:2);
            if(!live)
            {
                Press();
                Toggle();
                WaitFor(HasView,"immediate press and release start the panel");
                using (var p=FindView())
                {
                    WaitFor(()=>ViewMode(p,true),"pending click after immediate release");
                    Thread.Sleep(300);
                    Toggle();
                    WaitFor(()=>Hidden(p),"panel parked before exit");
                    CloseStage();
                    Must(p.WaitForExit(3000),"tray exit releases parked window immediately");
                }
            }
            return 0;
        }
        catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
