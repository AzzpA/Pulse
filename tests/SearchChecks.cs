using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using LightTask;

namespace LightTask
{
    internal sealed partial class MainWindow
    {
        internal void IsolateShell() { taskbarUpdatePending=true; }
        internal void KeyForTest(Keys key)
        {
            var m=new Message();
            if (!ProcessCmdKey(ref m,key)) throw new Exception("Unhandled key "+key);
        }
    }
}

internal static class SearchChecks
{
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h,int message,IntPtr w,IntPtr l);
    [DllImport("gdi32.dll")] static extern bool SetViewportOrgEx(IntPtr dc,int x,int y,IntPtr previous);
    [DllImport("user32.dll")] static extern bool GetCaretPos(out Point pos);
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")] static extern int WindowStyle(IntPtr h,int index);
    [DllImport("user32.dll")] static extern int GetWindowRgn(IntPtr h,IntPtr region);
    [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int l,int t,int r,int b);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);

    static void Verify(bool ok,string reason)
    {
        if (!ok) throw new Exception(reason);
        Console.WriteLine("PASS "+reason);
    }
    static void Pump(int ms)
    {
        var t=Stopwatch.StartNew();
        do { Application.DoEvents(); Thread.Sleep(4); } while(t.ElapsedMilliseconds<ms);
    }
    static bool Clipped(TextBox edit)
    {
        var r=CreateRectRgn(0,0,0,0);
        try {return GetWindowRgn(edit.Handle,r)==1;}
        finally {DeleteObject(r);}
    }
    static void Click(Control c,Point p)
    {
        IntPtr pos=(IntPtr)(p.X | (p.Y<<16));
        SendMessage(c.Handle,0x201,(IntPtr)1,pos);
        SendMessage(c.Handle,0x202,IntPtr.Zero,pos);
        Pump(25);
    }
    // Read the glass pass as premultiplied pixels. A normal RGB screenshot
    // can look correct while the EDIT area actually has zero alpha.
    static Bitmap Render(SearchField box)
    {
        var bmp=new Bitmap(box.Width,box.Height,PixelFormat.Format32bppPArgb);
        using (var g=Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            var dc=g.GetHdc();
            try
            {
                SendMessage(box.Handle,0x318,dc,(IntPtr)4);
                foreach (Control child in box.Controls)
                {
                    if (child==box.Input || !child.Visible) continue;
                    SetViewportOrgEx(dc,child.Left,child.Top,IntPtr.Zero);
                    SendMessage(child.Handle,0x318,dc,(IntPtr)4);
                    SetViewportOrgEx(dc,0,0,IntPtr.Zero);
                }
            }
            finally { g.ReleaseHdc(dc); }
        }
        return bmp;
    }
    static int CheckPixels(SearchField box,string label,bool save)
    {
        var edit=box.Input;
        var r=edit.Bounds;
        int background=Ui.Input.ToArgb();
        int painted=0,transparent=0,tail=0,highlight=0;
        // Only the idle placeholder extends close to the narrow right margin.
        int tailWidth=Ui.D(!edit.Focused && edit.TextLength==0 ? 8 : 45);
        int from=edit.SelectionStart,to=from+edit.SelectionLength;
        int first=edit.GetPositionFromCharIndex(from).X;
        int last=edit.GetPositionFromCharIndex(to).X;
        Point pos;
        if (to==edit.TextLength && GetCaretPos(out pos)) last=pos.X;
        using (var b=Render(box))
        {
            if (save) b.Save("check\\search-"+label+".png",ImageFormat.Png);
            for (int y=r.Top;y<r.Bottom;y++)
                for (int x=r.Left;x<r.Right;x++)
                {
                    Color pixel=b.GetPixel(x,y);
                    if (pixel.A!=255) transparent++;
                    if (pixel.ToArgb()==background) continue;
                    painted++;
                    if (x>=r.Right-tailWidth) tail++;
                    if (pixel.ToArgb()==SystemColors.Highlight.ToArgb())
                    {
                        highlight++;
                        // The last column can coincide with the caret's inclusive
                        // pixel edge at fractional display scaling.
                        if (!edit.Focused || to==from || x<r.Left+first-1 || x>r.Left+last)
                            throw new Exception(label+" highlight outside the selected characters at "+x+" expected "+(r.Left+first)+".."+(r.Left+last));
                    }
                }
        }
        if (!Clipped(edit) || (WindowStyle(edit.Handle,-20)&0x80000)!=0 || transparent!=0 || tail!=0)
            throw new Exception(label+" exposed GDI, transparent pixels="+transparent+", wrong background at right="+tail);
        if (edit.Focused && to>from && highlight==0)
            throw new Exception(label+" missing selection");
        if (edit.TextLength==0 && edit.Focused)
        {
            if (painted>Math.Max(1,SystemInformation.CaretWidth)*r.Height)
                throw new Exception(label+" unexpected empty highlight, pixels="+painted);
        }
        else if (painted<Ui.D(30)) throw new Exception(label+" missing text");
        return painted;
    }
    static void MoveCheck(MainWindow f,string label)
    {
        var box=f.search;
        var edit=box.Input;
        string text=edit.Text;
        bool focused=edit.Focused;
        int start=edit.SelectionStart,length=edit.SelectionLength;
        var before=f.Location;
        int redraws=0;
        InvalidateEventHandler count=delegate { redraws++; };
        box.Invalidated+=count;
        try
        {
            CheckPixels(box,label+"-before",false);
            SendMessage(f.Handle,0x231,IntPtr.Zero,IntPtr.Zero); // WM_ENTERSIZEMOVE
            for(int i=0;i<12;i++)
            {
                f.Location=new Point(before.X-Ui.D(12*(i+1)),before.Y-Ui.D(3*(i%4+1)));
                Pump(12);
                CheckPixels(box,label,i==5);
            }
            SendMessage(f.Handle,0x232,IntPtr.Zero,IntPtr.Zero); // WM_EXITSIZEMOVE
            Pump(35);
            CheckPixels(box,label+"-after",false);
            Verify(f.Location!=before && redraws>=12,label+" 12 moves repaint only opaque edit pixels");
            Verify(edit.Focused==focused && edit.Text==text && edit.SelectionStart==start && edit.SelectionLength==length,
                label+" focus, text and selection preserved while moving");
        }
        finally { box.Invalidated-=count; f.Location=before; }
    }
    static void CheckHint(SearchField box,string label)
    {
        Pump(25);
        var input=box.Input;
        Verify(!input.Focused && input.TextLength==0 && Clipped(input),label+" native edit has no paint area");
        int ink=CheckPixels(box,label,true);
        Verify(ink<input.Width*input.Height*0.45,label+" continuous background and legible hint");
    }
    static void Run()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        using(var f=new MainWindow(false,true))
        {
            f.IsolateShell();
            f.Show();
            f.pin.PerformClick();
            Pump(700);
            var box=f.search;
            var edit=box.Input;
            var handle=edit.Handle;
            var clear=box.Controls[1];
            Verify(f.Current!=null && f.grid.Model.Items.Count>0,"live snapshot available");
            f.pause.PerformClick();
            f.grid.Focus();
            CheckHint(box,"panel");
            f.KeyForTest(Keys.Control|Keys.F);
            MoveCheck(f,"panel-focused");
            f.grid.Focus();
            f.SetPanel(false);
            Pump(160);
            Console.WriteLine("Search rectangle {0}, native glass {1}",edit.Bounds,Glass.Native);
            CheckHint(box,"full");
            MoveCheck(f,"full-idle");
            Click(box,new Point(edit.Left+5,edit.Top+5));
            Verify(edit.Focused && Clipped(edit),"click placeholder focuses the native editor");
            int ink=CheckPixels(box,"cursor",true);
            Verify(ink==Math.Max(1,SystemInformation.CaretWidth)*edit.Height,"only an insertion caret on empty focus");
            MoveCheck(f,"full-focused");
            f.SetInterval(500);
            var old=f.Current;
            f.pause.PerformClick();
            for (int i=0;i<3;i++) MoveCheck(f,"live-focused");
            Verify(f.Current!=old && edit.Focused,"live refresh during window moves");
            f.pause.PerformClick();
            foreach(char c in "SearchChecks") SendMessage(edit.Handle,0x102,(IntPtr)c,IntPtr.Zero);
            Verify(edit.Text=="SearchChecks" && f.grid.Model.Items.Count>0 && clear.Visible,"keyboard input and live name filter");
            MoveCheck(f,"typed");
            int y=edit.Top+edit.Height/2;
            int a=edit.Left+edit.GetPositionFromCharIndex(1).X;
            int b=edit.Left+edit.GetPositionFromCharIndex(5).X;
            SendMessage(box.Handle,0x201,(IntPtr)1,(IntPtr)(a|(y<<16)));
            SendMessage(box.Handle,0x200,(IntPtr)1,(IntPtr)(b|(y<<16)));
            SendMessage(box.Handle,0x202,IntPtr.Zero,(IntPtr)(b|(y<<16)));
            Pump(30);
            Verify(edit.SelectedText=="earc" && !edit.Capture,"native drag selection via the visible search field");
            MoveCheck(f,"partial");
            f.KeyForTest(Keys.Control|Keys.F);
            Verify(edit.Focused && edit.SelectedText==edit.Text,"Ctrl+F selects query");
            MoveCheck(f,"all");
            string pid=ProcessOps.Self.ToString();
            edit.SelectedText=pid;
            Verify(f.grid.Model.Items.Exists(r=>r.Pid==ProcessOps.Self),"PID filter");
            edit.Text=new string('测',50)+"Chrome.exe";
            edit.Select(edit.TextLength,0);
            edit.ScrollToCaret();
            Point caret;
            Verify(GetCaretPos(out caret) && caret.X>0 && caret.X<=edit.Width,"long query scrolls the caret into view");
            using (var image=Render(box)) image.Save("check\\search-long.png",ImageFormat.Png);
            edit.Clear();
            foreach(char c in "中文窗口") SendMessage(edit.Handle,0x102,(IntPtr)c,IntPtr.Zero);
            Verify(edit.Text=="中文窗口","native Unicode input");
            MoveCheck(f,"typed-chinese");
            f.SetPanel(true);
            Pump(90);
            Verify(edit.Text=="中文窗口" && edit.Handle==handle && Clipped(edit),"nonempty Chinese text survives mode change");
            MoveCheck(f,"panel-chinese");
            Click(clear,new Point(clear.Width/2,clear.Height/2));
            Verify(edit.Focused && edit.TextLength==0 && !clear.Visible && Clipped(edit),"clear returns focus to the live editor");
            MoveCheck(f,"panel-cleared");
            f.grid.Focus();
            CheckHint(box,"cleared");
            f.KeyForTest(Keys.Control|Keys.F);
            Verify(edit.Focused && Clipped(edit),"Ctrl+F on empty field");
            f.KeyForTest(Keys.Tab);
            Verify(f.grid.ContainsFocus && Clipped(edit),"Tab leaves empty search");
            f.KeyForTest(Keys.Shift|Keys.Tab);
            Verify(edit.Focused && Clipped(edit),"back-tab refocuses search");
            f.SetPanel(false);
            edit.Focus();
            edit.Text="sample";
            f.KeyForTest(Keys.Escape);
            CheckHint(box,"escape");
            f.ClientSize=new Size(Ui.D(760),Ui.D(405));
            CheckHint(box,"narrow");
            edit.Focus();
            MoveCheck(f,"narrow-focused");
            f.grid.Focus();
            f.ClientSize=new Size(Ui.D(1112),Ui.D(700));
            for(int i=0;i<Ui.Palettes.Length;i++)
            {
                f.ApplyTheme(i,true);
                CheckHint(box,"theme"+i);
                edit.Focus();
                Verify(edit.Focused && Clipped(edit) && edit.BackColor==Ui.Input,"editor color "+i);
                MoveCheck(f,"focused-theme"+i);
                f.grid.Focus();
            }
            f.ApplyTheme(0,false);
            CheckHint(box,"solid");
            edit.Focus();
            MoveCheck(f,"solid-focused");
            for(int i=0;i<35;i++)
            {
                edit.Focus();
                if (!Clipped(edit)) throw new Exception("Native surface exposed on focus");
                edit.Text="Abc";
                edit.Clear();
                f.grid.Focus();
                if (!Clipped(edit)) throw new Exception("Idle edit overlaps the hint");
            }
            Verify(edit.Handle==handle,"35 focus cycles with one edit handle");
            f.Close();
        }
        Verify(Glass.BufferBytes==0,"drawing buffer released");
    }

    // Enter the private desktop before an STA can allocate a hidden OLE window.
    static int Main()
    {
        try
        {
            IsolatedDesktop.Enter();
            Preferences.Key=@"Software\PulseSearchTest-"+Guid.NewGuid().ToString("N");
            try { Run(); }
            finally { Microsoft.Win32.Registry.CurrentUser.DeleteSubKey(Preferences.Key,false); }
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}
