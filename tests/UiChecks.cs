using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using LightTask;

internal static class UiChecks
{
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")] static extern int GetWindowStyle(IntPtr hwnd,int index);
    static bool TaskbarStyle(Form f)
    {
        return (GetWindowStyle(f.Handle,-20)&0x40080)==0x40000;
    }
    static void Must(bool ok,string label)
    {
        if (!ok) throw new Exception(label+" FAILED");
        Console.WriteLine("PASS "+label);
    }
    static void Pump(int ms)
    {
        var watch=Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < ms) { Application.DoEvents(); Thread.Sleep(8); }
    }
    static void Until(Func<bool> ready,int ms=3000)
    {
        var watch=Stopwatch.StartNew();
        while (!ready() && watch.ElapsedMilliseconds < ms) Pump(15);
        if (!ready()) throw new TimeoutException("No matching GUI state in "+ms+" ms");
    }

    static void Snap(Form f,string file)
    {
        Pump(70);
        using(var b=new Bitmap(f.Width,f.Height))
        {
            f.DrawToBitmap(b,new Rectangle(Point.Empty,b.Size));
            b.Save("check\\"+file+".png",ImageFormat.Png);
        }
    }

    static bool Cmd(MainWindow f, Keys k)
    {
        var fun=typeof(MainWindow).GetMethod("ProcessCmdKey",BindingFlags.Instance|BindingFlags.NonPublic);
        return (bool)fun.Invoke(f,new object[] { new Message(), k });
    }

    static void Event(TaskGrid g, string name, EventArgs args)
    {
        var fun=typeof(TaskGrid).GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic);
        fun.Invoke(g,new object[] { args });
    }

    static void CheckModel()
    {
        var list = new TaskList();
        var sample=new Sample();
        var a = new TaskRow { Pid=42, Start=1, Name="Alpha.exe", Title="编辑器", Window=(IntPtr)3, Working=8, Cpu=9 };
        var b = new TaskRow { Pid=62, Start=1, Name="Beta.exe", Title="游戏", Window=(IntPtr)4, Working=16, Cpu=3, Hung=true };
        var c = new TaskRow { Pid=72, Start=1, Name="Test.exe", Working=64, Cpu=0 };
        sample.Rows.Add(a.Pid,a); sample.Rows.Add(b.Pid,b); sample.Rows.Add(c.Pid,c);
        list.Refresh(sample,false);
        Must(list.Items.Count==3 && list.Items[0]==c,"default working set descending");
        list.Select(2);
        list.ChangeSort(Column.Cpu); list.Refresh(sample,false);
        Must(list.Items[0]==a && list.Selected==a && list.SelectionIndex==0,"selection follows process");
        b.Cpu=92; list.Refresh(sample,true);
        Must(list.Items[0]==a && list.Items[1].Cpu==92,"hold order while moving pointer");
        list.Refresh(sample,false);
        Must(list.Items[0]==b && list.Selected==a, "live order after pointer rests");
        list.Tab=Filter.Hung; list.Refresh(sample,false);
        Must(list.Items.Count==1 && list.Items[0]==b && list.Selected==null,"hung-only filter");
        list.Tab=Filter.Apps; list.Query="编辑"; list.Refresh(sample,false);
        Must(list.Items.Count==1 && list.Items[0]==a,"Chinese window caption search");
        list.Tab=Filter.Background; list.Query="TeST"; list.Refresh(sample,false);
        Must(list.Items.Count==1 && list.Items[0]==c,"background and case-insensitive search");
        list.Select(0);
        sample.Rows[c.Pid]=new TaskRow { Name=c.Name, Pid=c.Pid,Start=9 };
        list.Refresh(sample,false);
        Must(list.Selected==null,"recycled PID does not inherit selection");
    }

    private static void CheckGrouping()
    {
        var model=new TaskList {Grouped=true};
        var s=new Sample();
        var a=new TaskRow {Name="Red.exe",Start=100,Pid=46,Cpu=14.3,Read=42,Working=200,Threads=3,Window=(IntPtr)3};
        var b=new TaskRow {Name="red.EXE",Start=101,Pid=50,Cpu=3.7,Read=8,Working=150,Threads=2};
        var c=new TaskRow {Name="Blue.exe",Start=102,Pid=60,Cpu=16,Working=290};
        s.Rows.Add(a.Pid,a); s.Rows.Add(b.Pid,b); s.Rows.Add(c.Pid,c);
        model.Refresh(s,false);
        var group=model.Items[0];
        Must(group.IsGroup && group.Members.Count==2 && model.Items.Count==2 && model.Matches==3,"group by name, count members once");
        Must(group.Working==350 && group.Read==50 && group.Write<0 && group.Cpu==18 && group.Threads==5 && group.HasWindow,"summary counters and unknown rates");
        Must(!a.IsGroup && a.Working==200 && !group.SameAs(a),"summaries never replace real sample data");
        Must(ProcessOps.Restriction(group)!=null && !Format.Info(group).Contains("PID"),"aggregate cannot be terminated or mistaken for PID");
        model.Select(0);
        Must(model.ToggleSelected() && model.Items.Count==4 && model.Items[1]==a,"expand shows individual processes");
        model.Select(2);
        model.Refresh(s,true);
        Must(model.Selected==b && model.SelectionIndex==2,"refresh keeps expanded selection");
        model.Select(0);
        Must(model.ToggleSelected() && model.Items.Count==2,"collapse after refresh");
        s.Rows.Remove(a.Pid);
        model.Refresh(s,false);
        Must(model.Selected==null && !model.Items.Any(x=>x.IsGroup),"disappearing group does not select its last member");
        s.Rows.Add(a.Pid,a);
        model.Query="50";
        model.Refresh(s,false);
        Must(model.Items.Count==1 && model.Items[0]==b,"filter before aggregation");
        model.Query="";model.Tab=Filter.Apps;
        model.Refresh(s,false);
        Must(model.Items.Count==1 && model.Items[0]==a,"group within the active tab");
    }

    private delegate bool WindowCallback(IntPtr w,IntPtr data);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern bool EnumThreadWindows(uint id, WindowCallback callback, IntPtr data);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr w,System.Text.StringBuilder t,int size);
    static IntPtr TestPopup()
    {
        var found=IntPtr.Zero;
        var name=new System.Text.StringBuilder(128);
        EnumThreadWindows(GetCurrentThreadId(), delegate(IntPtr w,IntPtr data) {
            if (GetClassName(w,name,name.Capacity)>0 && name.ToString()=="#32770")
            {
                found=w;
                return false;
            }
            return true;
        },IntPtr.Zero);
        return found;
    }
    [DllImport("user32.dll")] static extern IntPtr GetDlgItem(IntPtr h,int id);
    [DllImport("user32.dll")] static extern IntPtr GetFocus();
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h,uint msg,IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h,uint msg,IntPtr w, IntPtr l);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h,System.Text.StringBuilder t, int size);
    static void ConfirmOnOwnTest(MainWindow f,Process child,bool yes)
    {
        var target=f.grid.Model.Selected;
        if (!f.Paused || target==null || target.Pid!=child.Id || target.Parent!=ProcessOps.Self ||
            target.Start!=child.StartTime.ToFileTimeUtc() || target.Name!="ReaderChecks.exe" || !f.endTask.Enabled)
            throw new Exception("Wrong or disabled test target");
        bool answered=false, defaultNo=false;
        using (var watch=new System.Windows.Forms.Timer {Interval=75})
        {
            var elapsed=Stopwatch.StartNew();
            watch.Tick+=delegate {
                var popup=TestPopup();
                int pid;
                if (popup==f.Handle || popup==IntPtr.Zero || SystemReader.GetWindowThreadProcessId(popup,out pid)==0 || pid!=ProcessOps.Self) return;
                var text=new System.Text.StringBuilder(128);
                GetWindowText(popup,text,128);
                if (text.ToString()!="结束任务" || elapsed.ElapsedMilliseconds>2500)
                {
                    PostMessage(popup,0x10,IntPtr.Zero,IntPtr.Zero);
                    return;
                }
                var no=GetDlgItem(popup,7);
                var ok=GetDlgItem(popup,6);
                if (!answered && ok!=IntPtr.Zero && no!=IntPtr.Zero)
                {
                    defaultNo=GetFocus()==no || (SendMessage(popup,0x400,IntPtr.Zero,IntPtr.Zero).ToInt64() & 65535)==7;
                    answered=PostMessage(yes ? ok : no,0xF5, IntPtr.Zero, IntPtr.Zero);
                }
            };
            watch.Start();
            f.endTask.PerformClick();
            watch.Stop();
        }
        Must(answered && defaultNo,"confirmation for child with safe default No");
    }

    static void TestEndDialog(MainWindow f)
    {
        var file=System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"ReaderChecks.exe");
        using(var child=Process.Start(new ProcessStartInfo(file,"--sleeper") {UseShellExecute=false,CreateNoWindow=true}))
        {
            f.refresh.PerformClick();
            Until(()=>f.Current.Rows.ContainsKey(child.Id));
            f.search.Input.Text="ReaderChecks.exe";
            f.grid.SelectRow(f.grid.Model.Items.FindIndex(r=>r.Pid==child.Id),true);
            ConfirmOnOwnTest(f,child,false);
            Must(!child.HasExited,"No leaves own test child running");
            ConfirmOnOwnTest(f,child,true);
            Must(child.WaitForExit(2200) && child.ExitCode==1,"Yes ends only selected disposable child");
            Pump(200);
            f.refresh.PerformClick();
            Until(()=>!f.Current.Rows.ContainsKey(child.Id));
            Must(!f.endTask.Enabled && f.grid.Model.Selected==null,"exited target removed and deselected");
            f.search.Input.Clear();
        }
    }

    static void Test()
    {
        CheckModel();
        CheckGrouping();
        var watch=Stopwatch.StartNew();
        using (var f=new MainWindow { StartPosition=FormStartPosition.Manual, Location=new Point(-24000,-24000), ShowInTaskbar=false })
        {
            f.Show();
            Until(()=>f.Current!=null);
            Console.WriteLine("Form constructed to first populated model {0} ms; UI scale {1}; {2} processes",watch.ElapsedMilliseconds,Ui.Scale,f.Current.Rows.Count);
            var g=f.grid;
            Must(g.Model.Items.Count>5 && !f.endTask.Enabled,"window populated / no implicit selection");
            Must((g.Height-g.HeaderHeight)%g.RowHeight==0,"default size fits whole rows");
            Must(f.Current.Rows[ProcessOps.Self].HasWindow,"own application detected");
            f.SetInterval(500);
            Until(()=>f.Current.Cpu>=0);
            using (var paint = new Bitmap(g.Width,g.Height)) g.DrawToBitmap(paint,g.ClientRectangle);
            Pump(1850);
            Snap(f,"standard");
            var current=f.Current;
            f.pause.PerformClick();
            Pump(760);
            Must(f.Paused && current==f.Current,"pause stops refresh");
            f.refresh.PerformClick();
            Until(()=>current!=f.Current);
            Must(f.Paused && f.Current.Cpu>=0 && f.Current.Read>=0 && f.Current.Write>=0,"manual update while paused preserves rate data");
            TestEndDialog(f);
            Cmd(f,Keys.Control|Keys.F);
            f.search.Input.Text="UiCheCKs";
            Must(g.Model.Items.Any(r=>r.Pid==ProcessOps.Self),"search real image name");
            g.SelectRow(g.Model.Items.FindIndex(r=>r.Pid==ProcessOps.Self),true);
            Must(!f.endTask.Enabled && g.Model.Selected!=null,"end button disabled for app itself");
            f.search.Input.Text=ProcessOps.Self.ToString();
            Must(g.Model.Items.Any(r=>r.Pid==ProcessOps.Self),"PID filter");
            Cmd(f,Keys.Escape);
            f.tabs[1].PerformClick();
            Must(g.Model.Items.Count==f.Current.Apps && g.Model.Items.All(r=>r.HasWindow),"windowed filter");
            f.tabs[2].PerformClick();
            Must(g.Model.Items.All(r=>!r.HasWindow),"background filter");
            f.tabs[3].PerformClick();
            Must(g.Model.Items.All(r=>r.Hung),"unresponsive filter");
            f.tabs[0].PerformClick();
            f.search.Input.Text="not-a-real-process.zzzzz";
            Must(g.Model.Items.Count==0 && !f.endTask.Enabled,"empty search cannot end a task");
            Snap(f,"empty");
            Cmd(f,Keys.Escape);
            Must(g.Model.Items.Count==f.Current.Rows.Count,"Esc restores rows");
            Cmd(f,Keys.Control|Keys.D4);
            Must(g.Model.Sort==Column.Cpu && g.Model.Descending,"keyboard sort CPU");
            Event(g,"OnMouseDown",new MouseEventArgs(MouseButtons.Left,1,Ui.D(40),Ui.D(12),0));
            Must(g.Model.Sort==Column.Name && !g.Model.Descending,"header click");
            Event(g,"OnKeyDown",new KeyEventArgs(Keys.End));
            Must(g.Model.SelectionIndex==g.Model.Items.Count-1,"keyboard navigation");
            Event(g,"OnKeyDown",new KeyEventArgs(Keys.Home));
            Event(g,"OnMouseWheel",new MouseEventArgs(MouseButtons.None,0,Ui.D(50),Ui.D(100),-120));
            Event(g,"OnMouseDown",new MouseEventArgs(MouseButtons.Left,1,Ui.D(50),Ui.D(49),0));
            Must(g.Model.SelectionIndex>0,"wheel and row hit testing");
            f.pin.PerformClick(); Must(f.TopMost,"topmost on"); f.pin.PerformClick(); Must(!f.TopMost,"topmost off");
            f.density.PerformClick();
            Must(g.Compact,"compact mode");
            f.ClientSize=new Size(Ui.D(760),Ui.D(405));
            Cmd(f,Keys.Control|Keys.D5);
            Pump(220);
            Snap(f,"small");
            Must(f.search.Left>f.tabs[3].Right && f.endTask.Right<f.ClientSize.Width,"minimum widths");
            using(var detail=new DetailWindow(f.Current.Rows[ProcessOps.Self],Application.ExecutablePath,"12:30:00")
                {StartPosition=FormStartPosition.Manual, Location=f.Location})
            {
                detail.Show(f); Snap(detail,"detail"); detail.Close();
            }
            f.ClientSize=new Size(Ui.D(1280),Ui.D(800));
            f.SetInterval(2000); Must(f.speed.Text=="2 秒" && f.Paused,"rate selection retains pause");
            f.SetInterval(500);
            Cmd(f,Keys.F6); Until(()=>f.Current.Cpu>=0);
            Must(!f.Paused,"F6 resumes");
            f.WindowState=FormWindowState.Minimized;
            Pump(120);
            current=f.Current; Pump(800);
            Must(current==f.Current,"minimized sampling stopped");
            f.WindowState=FormWindowState.Normal;
            Until(()=>current!=f.Current);
            Must(f.Current.Cpu<0,"no stale rates on restore");
            f.Close();
        }
    }
    private static void CheckQuickPanel()
    {
        int gap=Ui.D(12);
        foreach (Screen monitor in Screen.AllScreens)
        {
            var work=monitor.WorkingArea;
            var panel=MainWindow.Place(work,Ui.D(221),Ui.D(36),gap,Ui.D(492));
            Must(work.Contains(panel) && work.Bottom-panel.Bottom==gap && work.Right-panel.Right==gap,
                "lower right inside work area "+work);
        }
        using(var f=new MainWindow(false,true))
        {
            f.Show();
            f.pin.PerformClick();
            Until(()=>f.Current!=null && f.Current.Cpu>=0);
            var work=Screen.FromRectangle(f.Bounds).WorkingArea;
            Must(f.PanelMode && f.grid.PanelMode && f.TopMost && !TaskbarStyle(f) && f.pin.Active,"panel style and keep open");
            Must(f.Right==work.Right-gap && f.Bottom==work.Bottom-gap,"actual bottom right inset");
            Must(f.grid.Left>=0 && f.grid.Right<=f.ClientSize.Width && f.search.Right<f.endTask.Left && !f.meters.Visible,"compact control layout");
            Pump(440);
            Snap(f,"panel-1.3");
            Must(f.Text=="Pulse" && f.theme.Visible && f.ramRank.Right<=f.theme.Left,"Pulse panel theme button is visible");
            f.pause.PerformClick();
            f.cpuRank.PerformClick();
            Must(f.grid.Model.Sort==Column.Cpu && f.grid.Model.Descending && f.cpuRank.Symbol==Glyph.SortDown,"CPU shortcut");
            f.cpuRank.PerformClick();
            Must(!f.grid.Model.Descending && f.cpuRank.Symbol==Glyph.SortUp,"second CPU click reverses order");
            f.ramRank.PerformClick();
            Must(f.grid.Model.Sort==Column.Memory && f.grid.Model.Descending && f.ramRank.Symbol==Glyph.SortDown,"memory shortcut");
            f.ramRank.PerformClick();
            Must(!f.grid.Model.Descending && f.ramRank.Symbol==Glyph.SortUp,"second memory click reverses order");
            f.ramRank.PerformClick();
            Cmd(f,Keys.Control|Keys.G);
            var model=f.grid.Model;
            int index=model.Items.FindIndex(x=>x.IsGroup);
            Must(model.Grouped && index>=0 && f.group.Active,"toggle grouping from keyboard");
            f.grid.SelectRow(index,true);
            var group=model.Selected;
            Must(!f.endTask.Enabled,"no bulk end action");
            Event(f.grid,"OnKeyDown",new KeyEventArgs(Keys.Right));
            Must(model.Expanded.Contains(group.Name) && !model.Items[index+1].IsGroup,"keyboard expand");
            Event(f.grid,"OnKeyDown",new KeyEventArgs(Keys.Left));
            Must(!model.Expanded.Contains(group.Name),"keyboard collapse");
            Snap(f,"pulse-groups");
            int row=model.SelectionIndex;
            if (row==0)
            {
                Event(f.grid,"OnMouseDown",new MouseEventArgs(MouseButtons.Left,1,Ui.D(16),f.grid.HeaderHeight+Ui.D(10),0));
                Must(model.Expanded.Contains(group.Name),"click chevron to expand");
                Event(f.grid,"OnMouseDoubleClick",new MouseEventArgs(MouseButtons.Left,2,Ui.D(85),f.grid.HeaderHeight+Ui.D(10),0));
                Must(!model.Expanded.Contains(group.Name),"double click group to collapse");
            }
            f.group.PerformClick();
            Must(!model.Grouped && model.Items.Count==f.Current.Rows.Count && Preferences.Get("Group",-1)==0,"restore raw list");
            for(int i=0;i<Ui.Palettes.Length;i++)
            {
                using(var menu=f.ThemeOptions())
                {
                    menu.Items[i].PerformClick();
                    Pump(70);
                    Must(Ui.ThemeIndex==i && f.search.Input.BackColor==Ui.Input && Preferences.Get("Theme",-1)==i,"choose and persist "+Ui.Theme.Title);
                }
            }
            using(var menu=f.ThemeOptions()) menu.Items[menu.Items.Count-1].PerformClick();
            Must(!Glass.Native && !Ui.Acrylic && Preferences.Get("Acrylic",-1)==0,"turn off glass");
            Snap(f,"pulse-light-panel");
            Ui.ApplyColors(2,true);
            Ui.LoadTheme();
            Must(!Ui.Acrylic && Ui.Theme.Light,"reload color and material settings");
            f.ApplyTheme(1,true);
            Must(Ui.Acrylic && Ui.ThemeIndex==1,"restore acrylic");
            f.search.Input.Text="UiChecks.exe";
            Must(f.grid.Model.Items.Count>0,"panel search");
            f.SetPanel(false);
            Must(f.search.Input.Text=="UiChecks.exe" && TaskbarStyle(f) && f.meters.Visible && !f.PanelMode,"expand preserves filter and shows meters");
            Must(f.theme.Visible && f.theme.Text=="主题" && Ui.ThemeIndex==1,"same theme in full window");
            // Let the queued Explorer taskbar registration finish before the
            // menu gets its own activation messages.
            Pump(220);
            using(var themes=f.ThemeOptions())
            {
                themes.Closed+=delegate(object sender,ToolStripDropDownClosedEventArgs e) {
                    Console.WriteLine("Theme menu closed by "+e.CloseReason);
                };
                themes.Show(f,new Point(f.theme.Left,f.theme.Bottom),ToolStripDropDownDirection.BelowRight);
                Pump(110);
                Console.WriteLine("Theme menu visible={0}, width={1}, required={2}",themes.Visible,themes.Width,Ui.D(188));
                Must(themes.Visible && themes.Width>=Ui.D(188),"theme menu fits the swatches at system scale");
                themes.Items[3].PerformClick();
                Pump(100);
                Must(Ui.ThemeIndex==3 && !themes.Visible && f.search.Input.Text=="UiChecks.exe","visible theme menu closes and preserves selection");
            }
            var mouse=typeof(Meters).GetMethod("OnMouseClick",BindingFlags.Instance|BindingFlags.NonPublic);
            mouse.Invoke(f.meters,new object[]{new MouseEventArgs(MouseButtons.Left,1,f.meters.Width*7/8,Ui.D(40),0)});
            Must(model.Sort==Column.Write && model.Descending && f.search.Input.Text=="UiChecks.exe","sort by write card preserves filter");
            f.SetPanel(true);
            Must(f.PanelMode && f.grid.Model.Items.Count>0,"return preserves quick search");
            f.search.Input.Clear();
            f.pin.PerformClick();
            Must(!f.pin.Active,"unpin");
            Cmd(f,Keys.Escape);
            Must(!f.Visible,"Esc closes panel");
        }
        Must(Glass.BufferBytes==0,"glass paint cache released");
        Preferences.Put("Interval",2000);
        Preferences.Put("Group",1);
        using (var restored=new MainWindow(false,true))
        {
            Must(restored.speed.Text=="2 秒" && restored.group.Active && restored.grid.Model.Grouped,"refresh interval and grouping settings reload");
        }
    }
    [STAThread] static int Main()
    {
        try
        {
            Preferences.Key=@"Software\PulseTest-"+Guid.NewGuid().ToString("N");
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            Test();
            CheckQuickPanel();
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e.ToString()); return 1; }
        finally { Microsoft.Win32.Registry.CurrentUser.DeleteSubKey(Preferences.Key,false); }
    }
}
