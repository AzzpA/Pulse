using System;
using System.Drawing;
using System.Diagnostics;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using LightTask;

namespace LightTask
{
    internal sealed partial class MainWindow
    {
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern int RegisterWindowMessage(string name);
        private static readonly int TaskbarButtonCreated=RegisterWindowMessage("TaskbarButtonCreated");
        internal int taskButtons;
        internal void CountTaskbarEvents() { SetStyle(ControlStyles.EnableNotifyMessage,true); }
        protected override void OnNotifyMessage(Message m)
        {
            if (m.Msg==TaskbarButtonCreated) taskButtons++;
            base.OnNotifyMessage(m);
        }
        internal void ParkForCheck() { ParkPanel(); }
        internal void ReopenForCheck() { ShowPrepared(false); }
        internal bool IdleForCheck { get { return parked && !timer.Enabled && !reading && !awayTimer.Enabled && idleTimer.Enabled; } }
        internal ActionButton KeyForCheck { get { return keyCommand; } }
        internal void PressKey(Keys key)
        {
            Message m=new Message();
            ProcessCmdKey(ref m,key);
        }
    }
}

internal static class InteractionChecks
{
    [DllImport("user32.dll")] static extern bool RedrawWindow(IntPtr h,IntPtr rect,IntPtr region,int flags);
    [DllImport("dwmapi.dll")] static extern int DwmFlush();
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")] static extern int Style(IntPtr hwnd,int index);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd,int cmd);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h,int message,IntPtr w,IntPtr l);
    static void Pump(int time)
    {
        var sw=Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds<time) {Application.DoEvents();Thread.Sleep(4);}
    }
    static void Check(bool value,string label)
    {
        if (!value) throw new InvalidOperationException(label);
        Console.WriteLine("PASS "+label);
    }
    static void ClickCard(MainWindow f,int index,bool desc)
    {
        var ctrl=f.meters;
        int x=(index*2+1)*ctrl.Width/8, y=ctrl.Height/2;
        // Exercise the WinForms mouse message path on our own control.
        IntPtr point=(IntPtr)(x|(y<<16));
        SendMessage(ctrl.Handle,0x201,(IntPtr)1,point);
        SendMessage(ctrl.Handle,0x202,IntPtr.Zero,point);
        Pump(60);
        var model=f.grid.Model;
        var column=new []{Column.Cpu,Column.Memory,Column.Read,Column.Write}[index];
        Check(model.Sort==column && model.Descending==desc && ctrl.ActiveCard==index && ctrl.Descending==desc,
            "native mouse click "+column+(desc ? " descending":" ascending"));
        var values=new List<double>();
        bool missing=false;
        foreach(var r in model.Items)
        {
            double value=index==0 ? r.Cpu : index==1 ? r.Working : index==2 ? r.Read : r.Write;
            if (value<0) {missing=true;continue;}
            if (missing) throw new Exception("Unknown values must come last");
            values.Add(value);
        }
        for(int i=1;i<values.Count;i++)
            if(desc ? values[i]>values[i-1] : values[i]<values[i-1]) throw new Exception("Unexpected ranking");
    }
    static void Press(ActionButton target,bool cancel)
    {
        int x=target.Left+target.Width/2,y=target.Top+target.Height/2;
        var pt=(IntPtr)(x|(y<<16));
        IntPtr hwnd=target.Surface.Handle;
        SendMessage(hwnd,0x201,(IntPtr)1,pt);
        SendMessage(hwnd,0x202,IntPtr.Zero,cancel?IntPtr.Zero:pt);
    }
    static void CheckCacheAndCommands(MainWindow f)
    {
        f.SetPanel(true);
        Press(f.expand,true);
        Check(f.PanelMode && !f.Capture,"releasing off the expand button cancels");
        f.grid.Focus();
        f.PressKey(Keys.Tab);
        Check(f.KeyForCheck==f.pin,"keyboard skips hidden density button");
        f.PressKey(Keys.Shift|Keys.Tab);
        Check(f.grid.ContainsFocus && f.KeyForCheck==null,"back-tab returns to grid");
        var screen=f.PointToScreen(new Point(f.expand.Left+6,f.expand.Top+6));
        var a=f.AccessibilityObject.HitTest(screen.X,screen.Y);
        Check(a!=null && a.Name=="完整窗口" && a.Role==AccessibleRole.PushButton && a.Bounds.Contains(screen),
            "accessible expand button bounds and name");
        f.search.Input.Text="exe";
        f.grid.SelectRow(0,true);
        var old=f.Current;
        var handle=f.grid.Handle;
        f.refresh.PerformClick();
        f.ParkForCheck();
        Pump(550);
        Check(f.IdleForCheck && !f.Visible && f.Current==null && f.grid.Model.Items.Count==0 && Glass.BufferBytes==0,
            "no hidden sampling or cached process rows including in-flight refresh");
        Check(f.grid.Model.Selected==null && !f.endTask.Enabled && !f.Paused && !f.pin.Active &&
            f.search.Input.Text.Length==0 && f.grid.Model.Sort==Column.Memory && f.grid.Model.Descending,
            "temporary filter, pin, pause, selection and sort reset");
        f.ReopenForCheck();
        f.pin.PerformClick();
        Pump(850);
        Check(f.Visible && f.PanelMode && f.grid.Handle==handle && f.Current!=null && f.Current!=old &&
            f.Current.When>old.When && f.grid.Model.Items.Count>0 && f.grid.Model.Selected==null && !f.endTask.Enabled,
            "reopen uses the same grid with a new snapshot and no selected task");
        f.grid.Focus();
        f.PressKey(Keys.Tab);
        f.PressKey(Keys.Space);
        Check(!f.pin.Active,"keyboard activation after reopen");
    }
    static void Perf(MainWindow f)
    {
        int recreated=0,resize=0,redrawn=0;
        f.HandleCreated+=delegate {recreated++;};
        f.Resize+=delegate {resize++;};
        f.grid.Invalidated+=delegate {redrawn++;};
        var results=new List<double>();
        var frames=new List<double>();
        bool fullStyle=true,quickStyle=true;
        IntPtr gridHandle=f.grid.Handle,editHandle=f.search.Input.Handle;
        var snapshot=f.Current;
        for(int i=0;i<7;i++)
        {
            int start=recreated,sz=resize,redraw=redrawn;
            DwmFlush();
            var watch=Stopwatch.StartNew();
            Press(f.expand,false);
            double set=watch.Elapsed.TotalMilliseconds;
            RedrawWindow(f.Handle,IntPtr.Zero,IntPtr.Zero,0x180);
            double painted=watch.Elapsed.TotalMilliseconds;
            DwmFlush();
            double frame=watch.Elapsed.TotalMilliseconds;
            results.Add(painted); frames.Add(frame);
            int ex=Style(f.Handle,-20);
            fullStyle &= !f.PanelMode && f.Visible && f.meters.Visible && f.FormBorderStyle==FormBorderStyle.Sizable &&
                (ex&0x80)==0 && (ex&0x40000)!=0 && GetWindow(f.Handle,4)==IntPtr.Zero;
            Console.WriteLine("expand {0}: set={1:F1} paint={2:F1} frame={3:F1} ms; HWND recreations={4}, resizes={5}, grid invalidations={6}, ex={7:X}",
                i+1,set,painted,frame,recreated-start,resize-sz,redrawn-redraw,ex);
            Pump(100);
            if (f.taskButtons<=i) Pump(150);
            Console.WriteLine("Taskbar button notifications {0}",f.taskButtons);
            if(i==6) break;
            f.SetPanel(true);
            ex=Style(f.Handle,-20);
            quickStyle &= f.PanelMode && f.Visible && f.TopMost && !f.meters.Visible && (ex&0x80)!=0 && (ex&0x40000)==0;
            Pump(85);
        }
        results.Sort();frames.Sort();
        Console.WriteLine("median paint={0:F2} ms, first composed frame={1:F2} ms. Total HWND recreations={2}; list HWND retained={3}",
            results[3],frames[3],recreated,f.grid.Handle==gridHandle);
        Check(recreated==0 && gridHandle==f.grid.Handle && editHandle==f.search.Input.Handle,"keep all window handles");
        Check(snapshot==f.Current && f.Paused && f.group.Active && Ui.ThemeIndex==3,"keep paused snapshot, grouping and palette");
        Check(f.taskButtons==7,"Explorer notified for every full window");
        Check(fullStyle,"full window is unowned, resizable, with app button");
        Check(quickStyle,"panel is a tray tool window with no app button");
        f.search.Input.Text="exe";
        f.TopMost=true;
        f.BringToFront();
        Pump(170);
        Console.WriteLine("initial {0} descending={1}",f.grid.Model.Sort,f.grid.Model.Descending);
        for(int i=0;i<4;i++)
        {
            int index=new []{1,0,2,3}[i];
            ClickCard(f,index,i>0);
            ClickCard(f,index,i==0);
        }
        Check(f.search.Input.Text=="exe" && f.Paused && snapshot==f.Current,"card clicks preserve query and pause");
        f.grid.SortBy(Column.Memory);
        Check(f.meters.ActiveCard==1 && f.meters.Descending,"table sets active card");
        f.grid.SortBy(Column.Name);
        Check(f.meters.ActiveCard<0,"non-meter sorting clears badge");
    }
    [STAThread]static int Main()
    {
        Preferences.Key=@"Software\PulseTest-"+Guid.NewGuid().ToString("N");
        try
        {
            Preferences.Put("Theme",3);Preferences.Put("Acrylic",1);Preferences.Put("Group",1);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            using(var f=new MainWindow(false,true))
            {
                f.CountTaskbarEvents();
                f.Show();
                f.pin.PerformClick();
                Pump(830);
                Check(f.PanelMode && f.Current!=null && f.grid.Model.Grouped,"sampled grouped panel");
                f.pause.PerformClick();
                Perf(f);
                CheckCacheAndCommands(f);
                f.Close();
            }
            Check(Glass.BufferBytes==0,"scratch strip released");
            return 0;
        }
        catch(Exception e) { Console.Error.WriteLine(e);return 1; }
        finally { Microsoft.Win32.Registry.CurrentUser.DeleteSubKey(Preferences.Key,false); }
    }
}
