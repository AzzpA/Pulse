using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using LightTask;

internal static class ToolbarChecks
{
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd,int msg,IntPtr wp,IntPtr lp);
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")] static extern int WindowStyle(IntPtr hwnd,int index);
    static IntPtr Pack(Point p) {return (IntPtr)((p.X&0xffff)|(p.Y<<16));}
    static int Hit(MainWindow f,Point p)
    {
        return SendMessage(f.Handle,0x84,IntPtr.Zero,Pack(f.PointToScreen(p))).ToInt32();
    }
    static void Must(bool ok,string label)
    {
        if(!ok) throw new InvalidOperationException(label);
        Console.WriteLine("PASS "+label);
    }
    static void Pump(int millis)
    {
        var clock=Stopwatch.StartNew();
        while(clock.ElapsedMilliseconds<millis){Application.DoEvents();Thread.Sleep(6);}
    }
    static Point Center(Control c) {return new Point(c.Left+c.Width/2,c.Top+c.Height/2);}
    static void Click(ActionButton button)
    {
        var l=Pack(Center(button));
        IntPtr h=button.Surface.Handle;
        SendMessage(h,0x201,(IntPtr)1,l);
        SendMessage(h,0x202,IntPtr.Zero,l);
        Pump(90);
    }
    static void MaximizeHit(MainWindow f,bool cancel)
    {
        Point button=Center(f.maximize);
        Must(Hit(f,button)==9,"maximize hit target");
        SendMessage(f.Handle,0xA1,(IntPtr)9,Pack(f.PointToScreen(button)));
        Must(f.Capture,"title button captured");
        SendMessage(f.Handle,0x202,IntPtr.Zero,Pack(cancel ? new Point(1,1) : button));
        Pump(210);
        Must(!f.Capture,"released title button");
    }
    static void DoubleTitle(MainWindow f)
    {
        var p=new Point(Ui.D(62),Ui.D(19));
        Must(Hit(f,p)==2,"title drag surface");
        SendMessage(f.Handle,0xa3,(IntPtr)2,Pack(f.PointToScreen(p)));
        Pump(210);
    }
    static void CheckLayout(MainWindow f)
    {
        var list=new[]{f.startup,f.theme,f.group,f.density,f.pin,f.refresh,f.speed,f.pause,f.minimize,f.maximize,f.closeWindow};
        int prev=Ui.D(148);
        foreach(var button in list)
        {
            if(!button.Visible || button.Left<prev || button.Top<0 || button.Bottom>f.meters.Top || button.Right>f.ClientSize.Width)
                throw new Exception("Toolbar layout failed at "+button.AccessibleName+" "+button.Bounds);
            prev=button.Right;
        }
        Console.WriteLine("outer={0} client={1} gridBottom={2}, expected={3}, meters={4}, tabsTop={5}",f.Bounds,f.ClientSize,
            f.grid.Bottom,f.ClientSize.Height-Ui.D(13),f.meters.Bounds,f.tabs[0].Top);
        Must(f.grid.Bottom==f.ClientSize.Height-Ui.D(13) && f.meters.Top==Ui.D(41) &&
            f.meters.Bottom==f.tabs[0].Top,"one top bar and no bottom toolbar at width "+f.ClientSize.Width);
        Must(Hit(f,Center(f.startup))==1 && Hit(f,Center(f.theme))==1 && Hit(f,Center(f.closeWindow))==1,
            "toolbar buttons not intercepted by drag area");
    }
    static void CheckTopEdge(MainWindow f)
    {
        int center=f.ClientSize.Width/2;
        Must(f.PointToScreen(Point.Empty).Y==f.Top,"toolbar starts at outer top edge");
        Must(Hit(f,new Point(center,2))==12 && Hit(f,new Point(2,2))==13 &&
            Hit(f,new Point(f.ClientSize.Width-3,2))==14,"top and both corners resize");
        Must(Hit(f,new Point(Ui.D(62),Ui.D(8)))==2,"drag immediately below resize zone");
    }
    static void TestWindow()
    {
        using (var f=new MainWindow())
        {
            f.Show(); f.TopMost=true;
            Pump(450);
            int style=WindowStyle(f.Handle,-16);
            Must((style & 0xC00000)==0 && (style&0xF0000)==0xF0000,"single title with native sizing frame");
            CheckTopEdge(f);
            CheckLayout(f);
            Must(!f.startup.Active && StartupSetting.Read()==StartupState.Off,"starts off when no Run value");
            f.search.Input.Text="exe";
            f.pause.PerformClick();
            Click(f.startup);
            using(var key=Registry.CurrentUser.OpenSubKey(StartupSetting.RunPath))
                Must(f.startup.Active && StartupSetting.Read()==StartupState.On &&
                    (string)key.GetValue("Pulse")=="\""+Application.ExecutablePath+"\" --tray" &&
                    key.GetValueKind("Pulse")==RegistryValueKind.String,"click creates exact quoted silent command");
            Click(f.startup);
            using(var key=Registry.CurrentUser.OpenSubKey(StartupSetting.RunPath))
                Must(!f.startup.Active && key.GetValue("Pulse")==null && (string)key.GetValue("Unrelated")=="keep",
                    "second click removes only Pulse");
            Must(f.Paused && f.search.Input.Text=="exe","startup change preserves running view");
            f.startup.PerformClick();
            Must(f.startup.Active,"keyboard activation can enable startup");
            MaximizeHit(f,true);
            Must(f.WindowState==FormWindowState.Normal,"release outside cancels maximize");
            MaximizeHit(f,false);
            var work=Screen.FromHandle(f.Handle).WorkingArea;
            var client=f.RectangleToScreen(f.ClientRectangle);
            Console.WriteLine("maximized: client={0}, work={1}",client,work);
            Must(f.WindowState==FormWindowState.Maximized && f.maximize.Symbol==Glyph.Restore &&
                work.Contains(client) && client.Width>work.Width-Ui.D(25) && client.Height>work.Height-Ui.D(25),
                "maximize fits work area and shows restore");
            CheckLayout(f);
            Must(Hit(f,new Point(22,1))==2,"maximized title reaches top without resize zone");
            MaximizeHit(f,false);
            Must(f.WindowState==FormWindowState.Normal && f.maximize.Symbol==Glyph.Maximize,"restore from maximize");
            CheckTopEdge(f);
            foreach (var screen in Screen.AllScreens)
            {
                if (screen.Bounds==Screen.FromHandle(f.Handle).Bounds) continue;
                var target=screen.WorkingArea;
                f.Location=new Point(target.X+(target.Width-f.Width)/2,target.Y+(target.Height-f.Height)/2);
                Pump(120);
                DoubleTitle(f);
                var bounds=f.RectangleToScreen(f.ClientRectangle);
                Must(f.WindowState==FormWindowState.Maximized && target.Contains(bounds) &&
                    bounds.Width>target.Width-Ui.D(25) && bounds.Height>target.Height-Ui.D(25),
                    "maximized on other monitor "+bounds);
                DoubleTitle(f);
                Must(f.WindowState==FormWindowState.Normal,"restored on other monitor");
                break;
            }
            DoubleTitle(f);
            Must(f.WindowState==FormWindowState.Maximized,"double-click title maximizes");
            DoubleTitle(f);
            Must(f.WindowState==FormWindowState.Normal,"double-click title restores");
            f.ClientSize=new Size(Ui.D(760),Ui.D(405));
            Pump(200); CheckLayout(f);
            Must(f.pause.Text=="" && f.pause.Symbol==Glyph.Play && f.density.Symbol==Glyph.Compact && f.startup.Text=="开机自启",
                "narrow layout retains switch label and tool icons");
            f.SetPanel(true);
            Must(!f.startup.Visible && !f.minimize.Visible && !f.closeWindow.Visible && f.group.Text=="合并" && f.pause.Text=="继续",
                "panel keeps its compact controls");
            f.pin.PerformClick();
            StartupSetting.Set(false);
            f.SetPanel(false);
            Pump(230); CheckLayout(f); CheckTopEdge(f);
            Must(!f.startup.Active && f.Paused && f.search.Input.Text=="exe","expand rereads state and preserves filter");
            f.startup.PerformClick();
            Click(f.minimize);
            Must(f.WindowState==FormWindowState.Minimized,"title minimize button");
            f.WindowState=FormWindowState.Normal;
            Pump(110);
            Click(f.closeWindow);
            Must(!f.Visible,"title close button");
        }
        using(var f=new MainWindow())
        {
            f.Show(); Pump(120);
            Must(f.startup.Active,"new view reads existing silent startup");
            f.Close();
        }
    }

    [STAThread] static int Main()
    {
        string temp=@"Software\PulseTest-"+Guid.NewGuid().ToString("N");
        Preferences.Key=temp;
        StartupSetting.RunPath=temp+"-Run";
        StartupSetting.ApprovalPath=temp+"-Approval";
        try
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            using(var key=Registry.CurrentUser.CreateSubKey(StartupSetting.RunPath))
                key.SetValue("Unrelated","keep");
            TestWindow();
            using(var key=Registry.CurrentUser.CreateSubKey(StartupSetting.ApprovalPath))
            {
                key.SetValue("Pulse",new byte[]{3,0,0,0},RegistryValueKind.Binary);
                Must(StartupSetting.Read()==StartupState.Blocked && StartupSetting.Set(true)==StartupState.Blocked,
                    "detect Windows-disabled entry and respect system approval");
                key.SetValue("Pulse",new byte[]{2,0,0,0},RegistryValueKind.Binary);
                Must(StartupSetting.Read()==StartupState.On,"Windows-approved startup");
            }
            using(var key=Registry.CurrentUser.OpenSubKey(StartupSetting.RunPath,true))
            {
                key.SetValue("Pulse","another.exe");
                Must(StartupSetting.Set(true)==StartupState.Conflict && StartupSetting.Set(false)==StartupState.Conflict &&
                    (string)key.GetValue("Pulse")=="another.exe","other startup command protected");
            }
            return 0;
        }
        catch(Exception ex) { Console.Error.WriteLine(ex);return 1; }
        finally
        {
            foreach (var suffix in new []{"-Run","-Approval",""})
                Registry.CurrentUser.DeleteSubKey(temp+suffix,false);
        }
    }
}
