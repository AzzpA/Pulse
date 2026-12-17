using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using LightTask;

internal static class GlassChecks
{
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point p);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr w,out int pid);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd,int msg,IntPtr w,IntPtr l);
    [DllImport("dwmapi.dll")] static extern int DwmFlush();
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h,int cmd);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int width,int height,uint flags);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr w,int what,out int v,int n);

    [StructLayout(LayoutKind.Sequential)]
    private struct Frame { public int Left,Top,Right,Bottom; }
    [DllImport("dwmapi.dll",EntryPoint="DwmGetWindowAttribute")]
    private static extern int ReadFrame(IntPtr window,int attribute,out Frame rect,int bytes);

    private sealed class Backdrop:Form
    {
        public bool Inverted;
        protected override void OnPaint(PaintEventArgs e)
        {
            var box=ClientRectangle;
            using (var bg=new LinearGradientBrush(box,Inverted ? Color.WhiteSmoke:Color.FromArgb(62,28,111),Inverted ? Color.Black: Color.FromArgb(244,122,141),20f))
                e.Graphics.FillRectangle(bg,box);
            using (var stripe=new SolidBrush(Inverted ? Color.Navy : Color.FromArgb(86,179,211)))
                e.Graphics.FillEllipse(stripe,Width*2/3,-Height/4,Width/2,Height);
            using (var spot=new SolidBrush(Inverted ? Color.Black : Color.FromArgb(255,220,164)))
                e.Graphics.FillEllipse(spot,-Width/4,Height*2/3,Width,Height);
            using (var f=new Font("Segoe UI",16))
                for(int i=15;i<Height;i+=75) e.Graphics.DrawString("Blur test    1234567890    Sharp edges    Windows   1234567890    Visible?",f,Brushes.White,12,i);
        }
    }
    private static void Pump(int ms)
    {
        var sw=Stopwatch.StartNew();
        while(sw.ElapsedMilliseconds<ms) {Application.DoEvents();Thread.Sleep(6);}
    }
    private static void Assert(bool ok,string label)
    {
        if (!ok) throw new InvalidOperationException(label);
        Console.WriteLine("PASS "+label);
    }
    private static Bitmap Shot(MainWindow f,Backdrop b)
    {
        return CaptureArea(f,b,f.RectangleToScreen(f.ClientRectangle));
    }
    private static Bitmap CaptureArea(MainWindow f,Backdrop b,Rectangle visible)
    {
        // A notification or tool window can enter the topmost band during
        // the test. Restore the two test windows' order before checking it.
        if (GetWindow(f.Handle,2)!=b.Handle)
        {
            SetWindowPos(b.Handle,f.Handle,0,0,0,0,0x13); // no size, move or activation
            Pump(140);
            DwmFlush();
        }
        if (!b.Visible || !b.Bounds.Contains(visible) || GetWindow(f.Handle,2)!=b.Handle)
            throw new Exception("Test backdrop must be directly behind this window.");
        for (int y=2;y<visible.Height;y+=70) for(int x=12;x<visible.Width;x+=70)
        {
            int owner;
            GetWindowThreadProcessId(WindowFromPoint(new Point(visible.Left+x,visible.Top+y)),out owner);
            if(owner!=ProcessOps.Self) throw new Exception("Window occluded at "+x+","+y+" by PID "+owner+"; expected "+ProcessOps.Self);
        }
        var bmp=new Bitmap(visible.Width,visible.Height);
        using(var g=Graphics.FromImage(bmp))g.CopyFromScreen(visible.Location,Point.Empty,visible.Size);
        return bmp;
    }
    private static void CheckTop(MainWindow f,Backdrop b,string name)
    {
        // Include the entire composited top edge. A client-only image hides any
        // stripe reserved above the toolbar by the window manager.
        Frame frame;
        if (ReadFrame(f.Handle,9,out frame,Marshal.SizeOf(typeof(Frame)))!=0)
            throw new Exception("Could not read the visible DWM frame.");
        int y=f.PointToScreen(Point.Empty).Y;
        int gap=y-frame.Top;
        var rect=Rectangle.FromLTRB(frame.Left,frame.Top,frame.Right,y+f.meters.Top+Ui.D(8));
        using(var image=CaptureArea(f,b,rect))
        {
            image.Save("check\\"+name+".png",ImageFormat.Png);
            // The frame origin can be correct even when the native painter has
            // overwritten the first few rows. Look for a sustained horizontal
            // seam, allowing short changes at individual controls.
            int run=0,longest=0;
            for (int x=Ui.D(10);x<image.Width-Ui.D(10);x++)
            {
                Color top=image.GetPixel(x,Ui.D(3)), below=image.GetPixel(x,Ui.D(8));
                int delta=Math.Abs(top.R-below.R)+Math.Abs(top.G-below.G)+Math.Abs(top.B-below.B);
                run=delta>100 ? run+1 : 0;
                longest=Math.Max(longest,run);
            }
            Assert(longest<Ui.D(14),name+" continuous paint across upper edge, longest seam "+longest+"px");
        }
        Console.WriteLine("{0}: visible frame top={1}, toolbar top={2}, gap={3}px",name,frame.Top,y,gap);
        Assert(Math.Abs(gap)<=1,"toolbar touches visible frame");
    }
    private static void CheckFrameRepaint(MainWindow f,Backdrop back,string label)
    {
        const int ncPaint=0x85,ncActivate=0x86;
        bool wasActive=GetForegroundWindow()==f.Handle;
        try
        {
            SendMessage(f.Handle,ncPaint,(IntPtr)1,IntPtr.Zero);
            Pump(85); DwmFlush();
            CheckTop(f,back,label+"-paint");
            SendMessage(f.Handle,ncActivate,IntPtr.Zero,IntPtr.Zero);
            Pump(130); DwmFlush();
            CheckTop(f,back,label+"-inactive");
            SendMessage(f.Handle,ncActivate,(IntPtr)1,IntPtr.Zero);
            Pump(135); DwmFlush();
            CheckTop(f,back,label+"-active");
            // A live sample repaints only the central status area. Confirm
            // that this cannot leave white strips on either side of it.
            if (!f.Paused)
            {
                Sample previous=f.Current;
                f.refresh.PerformClick();
                var elapsed=Stopwatch.StartNew();
                while (f.Current==previous && elapsed.ElapsedMilliseconds<2200) Pump(20);
                Assert(f.Current!=previous,"sample updated after frame activation");
                Pump(100); DwmFlush();
                CheckTop(f,back,label+"-refresh");
            }
        }
        finally {SendMessage(f.Handle,ncActivate,wasActive?(IntPtr)1:IntPtr.Zero,IntPtr.Zero);}
    }
    private static void Center(MainWindow f,Backdrop b)
    {
        var r=Screen.PrimaryScreen.WorkingArea;
        f.Location=new Point(r.Left+(r.Width-f.Width)/2,r.Top+(r.Height-f.Height)/2);
        b.Bounds=Rectangle.Inflate(f.Bounds,20,20);
        b.Refresh();
    }
    private static void SaveView(MainWindow f,Backdrop back,string name)
    {
        Center(f,back);
        int attr=0;
        int result=DwmGetWindowAttribute(f.Handle,38,out attr,4);
        f.BringToFront();
        f.Activate();
        TrayHost.SetForegroundWindow(f.Handle);
        Pump(670);
        bool active=GetForegroundWindow()==f.Handle;
        if (Glass.Native) Assert(result==0 && attr==3,"native acrylic requested");
        Assert(Glass.BufferBytes>0 && Glass.BufferBytes<=(f.ClientSize.Width+255)*128*4,"bounded paint buffer");
        Console.WriteLine("{0} {1} native={2} attr={3}/{4} focus={5} buffer={6}",name,f.Bounds,Glass.Native,result,attr,GetForegroundWindow()==f.Handle,Glass.BufferBytes);
        using(var first=Shot(f,back))
        {
            first.Save("check\\"+name+".png",ImageFormat.Png);
            back.Inverted=true;
            back.Refresh();
            Pump(520);
            using(var second=Shot(f,back))
            {
                second.Save("check\\"+name+"-alt.png",ImageFormat.Png);
                int points=0;
                double delta=0;
                for(int y=f.grid.Top+f.grid.HeaderHeight+4;y<f.grid.Bottom-10;y+=f.grid.RowHeight)
                    for(int x=f.grid.Left+42;x<f.grid.Right-60;x+=33)
                    {
                        Color p=first.GetPixel(x,y),q=second.GetPixel(x,y);
                        delta+=Math.Abs(p.R-q.R)+Math.Abs(p.G-q.G)+Math.Abs(p.B-q.B);points++;
                    }
                double change=delta/points/3.0;
                Console.WriteLine("Underlay change per channel {0:F2}",change);
                if (active && GetForegroundWindow()==f.Handle && Glass.Native)
                    Assert(change>2.0,"blurred background responds to underlay");
                else Console.WriteLine("SKIP active blur check (inactive or unavailable)");
            }
        }
        back.Inverted=false;
        back.Refresh();
    }

    [STAThread]static int Main()
    {
        Preferences.Key=@"Software\PulseTest-"+Guid.NewGuid().ToString("N");
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        try
        {
            StartupSetting.RunPath=Preferences.Key;
            StartupSetting.ApprovalPath=Preferences.Key+"-approval";
            StartupSetting.Set(true);
            Preferences.Put("Theme",3);
            Preferences.Put("Group",1);
            using(var b=new Backdrop { ShowInTaskbar=false, Text="Pulse玻璃对照检查", TopMost=true, FormBorderStyle=FormBorderStyle.None, StartPosition=FormStartPosition.Manual })
            using(var f=new MainWindow(false,true))
            {
                b.Bounds=Rectangle.Inflate(f.Bounds,20,20);
                b.Show();
                f.Show();
                f.TopMost=true; f.BringToFront();
                f.pin.PerformClick();
                f.Activate();
                Pump(50);
                f.SetInterval(500);
                Pump(1650);
                Assert(f.PanelMode && f.Current!=null && f.grid.Model.Items.Count>0,"panel populated");
                f.SetInterval(1000);
                f.pause.PerformClick();
                SaveView(f,b,"pulse-top-panel");
                using(var menu=f.ThemeOptions())
                {
                    menu.Show(f,new Point(f.theme.Right,f.theme.Bottom),ToolStripDropDownDirection.BelowLeft);
                    Pump(210);
                    Assert(menu.Visible && menu.Items.Count==Ui.Palettes.Length+2,"theme menu in panel");
                    using(var pic=new Bitmap(menu.Width,menu.Height))
                    {
                        menu.DrawToBitmap(pic,menu.ClientRectangle);
                        pic.Save("check\\pulse-menu.png");
                    }
                    menu.Items[1].PerformClick();
                    Pump(80);
                    Assert(Ui.ThemeIndex==1 && !menu.Visible,"visible menu dispatches and closes");
                }
                f.ApplyTheme(3,true);
                Pump(250);
                using(var pic=Shot(f,b))pic.Save("check\\pulse-top-group.png");
                f.SetPanel(false);
                if (!f.TopMost) f.pin.PerformClick();
                Center(f,b);
                f.BringToFront();
                Pump(220);
                Assert(!f.PanelMode && f.meters.Visible,"full layout");
                Assert(f.startup.Active && f.startup.Visible && f.startup.Bottom<=f.meters.Top,"startup switch in unified title bar");
                f.pause.PerformClick();
                Pump(1200);
                SaveView(f,b,"pulse-top-window");
                var normal=f.Size;
                CheckTop(f,b,"pulse-frame-glass");
                CheckFrameRepaint(f,b,"pulse-glass");
                f.ClientSize=new Size(Ui.D(760),Ui.D(405));
                Center(f,b);
                Pump(290);
                CheckTop(f,b,"pulse-frame-small");
                using(var pic=Shot(f,b))pic.Save(@"check\pulse-top-small.png");
                f.Size=normal;
                Center(f,b);
                Pump(180);
                int group=f.grid.Model.Items.FindIndex(r=>r.IsGroup);
                if(group>=0)
                {
                    f.grid.SelectRow(group,true);
                    f.grid.ToggleGroup();
                }
                f.pause.PerformClick();
                f.startup.PerformClick();
                f.ApplyTheme(5,false);
                Pump(260);
                Assert(Ui.Theme.Light && !Glass.Native,"light solid palette");
                CheckTop(f,b,"pulse-frame-solid");
                CheckFrameRepaint(f,b,"pulse-solid");
                using(var pic=Shot(f,b))pic.Save("check\\pulse-top-light.png");
                f.startup.PerformClick();
                f.ApplyTheme(2,true);
                f.search.Input.Focus();
                f.search.Input.Text="exe";
                f.grid.SelectRow(2,true);
                Pump(190);
                using(var pic=Shot(f,b))pic.Save("check\\pulse-top-blue.png");
                f.search.Input.Clear();
                f.SetPanel(true);
                var pausedSample=f.Current;
                f.pause.PerformClick();
                // A rate needs two samples after resume. Wait for the data itself
                // rather than testing while the second sample is still queued.
                var resume=Stopwatch.StartNew();
                while ((f.Current==pausedSample || f.Current.Cpu<0) && resume.ElapsedMilliseconds<3000) Pump(20);
                Console.WriteLine("Panel resumed in {0}ms",resume.ElapsedMilliseconds);
                Assert(f.PanelMode && !f.Paused && f.Current!=pausedSample && f.Current.Cpu>=0,"restored live panel");
                Console.WriteLine("Buffer {0} KiB",Glass.BufferBytes/1024);
                f.Close();b.Close();
            }
            Assert(Glass.BufferBytes==0,"buffer freed on close");
            return 0;
        }
        catch(Exception ex) { Console.Error.WriteLine(ex);return 1; }
        finally { Microsoft.Win32.Registry.CurrentUser.DeleteSubKey(Preferences.Key,false); }
    }
}
