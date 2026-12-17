using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LightTask
{
    internal sealed partial class MainWindow
    {
        internal readonly ActionButton startup=new ActionButton("开机自启",Glyph.None) {
            IsSwitch=true, TabIndex=16, AccessibleRole=AccessibleRole.CheckButton };
        internal readonly ActionButton minimize=new ActionButton("",Glyph.Minimize) { AccessibleName="最小化",TabIndex=17 };
        internal readonly ActionButton maximize=new ActionButton("",Glyph.Maximize) { AccessibleName="最大化",TabIndex=18 };
        internal readonly ActionButton closeWindow=new ActionButton("",Glyph.Close) { AccessibleName="关闭窗口",TabIndex=19 };
        private const int CompactToolbarWidth=963;
        private bool? compactToolbar;
        private StartupState? shownStartup;
        private static int ToolbarHeight {get {return Ui.D(41);}}
        private static int BottomMargin {get {return Ui.D(13);}}
        private static int ListTop {get {return ToolbarHeight+Ui.D(98)+Ui.D(61);}}

        private void InitToolbar()
        {
            AddCommands(startup,minimize,maximize,closeWindow);
            startup.Click+=delegate {
                var state=StartupSetting.Set(!startup.Active);
                UpdateStartup(state);
                if (state==StartupState.On) ShowNotice("登录后仅在托盘运行");
                else if (state==StartupState.Off) ShowNotice("已关闭开机自启");
                else
                {
                    string message=state==StartupState.Blocked
                        ? "Windows 已禁用 Pulse 的启动项。请在 Windows 设置的「应用 → 启动」中允许 Pulse。"
                        : state==StartupState.Conflict ? "名为 Pulse 的启动项已指向其他命令。为避免覆盖，未修改该项。"
                        : "无法更新启动项，请检查当前用户的写入权限和程序路径长度。";
                    MessageBox.Show(this,message,"Pulse · 开机自启",MessageBoxButtons.OK,MessageBoxIcon.Information);
                    UpdateStartup(StartupSetting.Read());
                }
            };
            Activated+=delegate { if (!PanelMode) UpdateStartup(StartupSetting.Read()); };
            minimize.Click+=delegate {WindowState=FormWindowState.Minimized;};
            maximize.Click+=delegate {WindowState=WindowState==FormWindowState.Maximized ?
                FormWindowState.Normal : FormWindowState.Maximized;};
            closeWindow.Click+=delegate {Close();};
            SetHint(minimize,trayManaged ? "最小化到托盘" : "最小化");
            SetHint(maximize,"最大化");
            SetHint(closeWindow,trayManaged ? "关闭窗口，保留托盘图标" : "关闭窗口");
        }

        private void UpdateStartup(StartupState state)
        {
            if (shownStartup==state) return;
            shownStartup=state;
            startup.Active=state==StartupState.On;
            string hint;
            switch (state)
            {
                case StartupState.On: hint="已开启，登录后只在托盘运行"; break;
                case StartupState.Off: hint="已关闭，点击开启登录后静默启动"; break;
                case StartupState.Conflict: hint="同名启动项指向其他命令"; break;
                case StartupState.Blocked: hint="Windows 已禁用 Pulse 启动项"; break;
                default: hint="暂时无法访问 Windows 启动项"; break;
            }
            startup.AccessibleName="开机自启，"+hint;
            SetHint(startup,hint);
            startup.Invalidate();
        }

        private void SetToolbarMode(bool panel)
        {
            if (panel)
            {
                compactToolbar=null;
                theme.Text="";
                pin.Text="固定";
                group.Text="合并";
                pause.Text=Paused?"继续":"暂停";
                SetMaxHover(false);
            }
            else UpdateStartup(StartupSetting.Read());
            startup.Visible=minimize.Visible=maximize.Visible=closeWindow.Visible=!panel;
        }

        private void ArrangeToolbar(int width)
        {
            bool small=width<Ui.D(CompactToolbarWidth);
            bool zoom=WindowState==FormWindowState.Maximized;
            Glyph icon=zoom ? Glyph.Restore : Glyph.Maximize;
            if (maximize.Symbol!=icon)
            {
                maximize.Symbol=icon;
                maximize.AccessibleName=zoom ? "向下还原" : "最大化";
                SetHint(maximize,maximize.AccessibleName);
                maximize.Invalidate();
            }
            int h=ToolbarHeight, bw=Ui.D(44);
            PositionControl(closeWindow,width-bw,0,bw,h);
            PositionControl(maximize,width-2*bw,0,bw,h);
            PositionControl(minimize,width-3*bw,0,bw,h);
            if (compactToolbar!=small)
            {
                compactToolbar=small;
                theme.Text=small ? "" : "主题";
                group.Text=small ? "" : "合并";
                density.Symbol=small ? Glyph.Compact : Glyph.None;
                density.Text=small ? "" : "紧凑";
                pin.Text=small ? "" : "置顶";
                pause.Text=small ? "" : Paused ? "继续" : "暂停";
            }
            int cursor=width-3*bw-Ui.D(12);
            Action<ActionButton,int> place=delegate(ActionButton b,int w) {
                cursor-=Ui.D(w);
                PositionControl(b,cursor,(h-Ui.D(30))/2,Ui.D(w),Ui.D(30));
                cursor-=Ui.D(2);
            };
            place(pause,small ? 34 : 67);
            place(speed,73);
            place(refresh,35);
            cursor-=Ui.D(13);
            place(pin,small ? 34 : 67);
            place(density,small ? 34 : 51);
            place(group,small ? 34 : 66);
            place(theme,small ? 34 : 66);
            cursor-=Ui.D(13);
            place(startup,108);
        }

        private string StatusDetail()
        {
            var r=grid.Model.Selected;
            if (statusError.Length>0) return statusError;
            if (notice.Length>0) return notice;
            if (r!=null && r.IsGroup) return r.Members.Count+" 个进程  ·  "+r.Name;
            if (r!=null) return "PID "+r.Pid+"  ·  "+(ProcessOps.Restriction(r) ?? r.Name);
            if (Current==null) return "";
            string text=grid.Model.Matches+" 个进程";
            if (grid.Model.Matches==Current.Rows.Count) return text+"  ·  "+Format.N(Current.Threads,"N0")+" 个线程";
            return text+"  ·  共 "+Current.Rows.Count+" 个";
        }

        private void PaintToolbar(Graphics g)
        {
            int h=ToolbarHeight, y=h/2;
            int icon=Ui.D(21);
            if (Icon!=null) g.DrawIcon(Icon,new Rectangle(Ui.D(16),(h-icon)/2,icon,icon));
            Ui.Text(g,"Pulse",Ui.Strong,Ui.Ink,new Rectangle(Ui.D(44),0,Ui.D(48),h));
            int line=Ui.D(16);
            foreach (int x in new []{Ui.D(96), (startup.Right+theme.Left)/2, (pin.Right+refresh.Left)/2, (pause.Right+minimize.Left)/2})
                Ui.Box(g,Ui.Line,x,y-line/2,1,line);

            bool error=statusError.Length>0;
            Color dot=error ? Ui.Red : Paused ? Ui.Amber : Current==null ? Ui.Faint : Ui.Green;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            int size=Ui.D(7);
            using(var brush=new SolidBrush(dot)) g.FillEllipse(brush,Ui.D(110),y-size/2,size,size);
            int start=Ui.D(124), room=startup.Left-Ui.D(10)-start;
            string state=error ? "读取失败" : Paused ? "已暂停" : Current==null ? "正在读取" : Current.When.ToString("HH:mm:ss");
            string detail=StatusDetail();
            int sw=Ui.Width(g,state,Ui.Small)+Ui.D(12);
            if (room<sw+Ui.D(85))
            {
                if (notice.Length>0 && !error && Ui.Width(g,notice,Ui.Small)<=room) state=notice;
                detail="";
            }
            Ui.Text(g,state,Ui.Small,error?Ui.Red:Paused?Ui.Amber:Ui.Muted,new Rectangle(start,0,room,h));
            if (detail.Length>0)
                Ui.Text(g,detail,Ui.Small,error?Ui.Red:Ui.Faint,new Rectangle(start+sw,0,room-sw,h));
        }

        // Let the system move/resize the existing window and handle title-bar
        // double clicks. Only the blank area, logo and status text are draggable.
        private const int HitMax=9;
        [StructLayout(LayoutKind.Sequential)]
        private struct TrackInfo { public int Size,Flags; public IntPtr Window; public int HoverTime; }
        [DllImport("user32.dll")] private static extern bool TrackMouseEvent(ref TrackInfo info);
        private bool pressingMax;

        private void SetMaxHover(bool value)
        {
            if (maximize.CaptionHover==value) return;
            maximize.CaptionHover=value;
            maximize.Invalidate();
            if (value)
            {
                var info=new TrackInfo {Size=Marshal.SizeOf(typeof(TrackInfo)),Flags=0x12,Window=Handle};
                TrackMouseEvent(ref info);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MaxInfo { public Point Reserved,Size,Position,MinTrack,MaxTrack; }
        [StructLayout(LayoutKind.Sequential)]
        private struct FrameRect { public int Left,Top,Right,Bottom; }
        [DllImport("user32.dll")] private static extern bool AdjustWindowRectEx(ref FrameRect bounds,int style,bool menu,int extras);

        // The normal window draws into the top sizing border. Keep the side
        // and bottom insets calculated by Windows for the current frame and DPI.
        protected override Size SizeFromClientSize(Size client)
        {
            Size outer=base.SizeFromClientSize(client);
            if (!PanelMode) outer.Height-=(outer.Height-client.Height)/2;
            return outer;
        }

        protected override void SetClientSizeCore(int width,int height)
        {
            // Form otherwise caches a client height which assumes two borders,
            // even after WM_SIZE has delivered the real height to our controls.
            if (PanelMode || WindowState!=FormWindowState.Normal) base.SetClientSizeCore(width,height);
            else Size=SizeFromClientSize(new Size(width,height));
        }

        private static void FitWorkArea(IntPtr hwnd,IntPtr data)
        {
            // A thick frame without WS_CAPTION otherwise covers the taskbar.
            var screen=Screen.FromHandle(hwnd);
            var area=screen.WorkingArea;
            var edge=new FrameRect();
            if (!AdjustWindowRectEx(ref edge,GetWindowLong(hwnd,StyleIndex),false,GetWindowLong(hwnd,ExStyleIndex))) return;
            var info=(MaxInfo)Marshal.PtrToStructure(data,typeof(MaxInfo));
            info.Position=new Point(area.Left-screen.Bounds.Left+edge.Left,area.Top-screen.Bounds.Top+edge.Top);
            info.Size=new Point(area.Width+edge.Right-edge.Left,area.Height+edge.Bottom-edge.Top);
            Marshal.StructureToPtr(info,data,false);
        }

        protected override void WndProc(ref Message m)
        {
            const int hitTest=0x84,ncMove=0xA0,ncDown=0xA1,ncDoubleClick=0xA3,ncLeave=0x2A2;
            // Pulse owns the title strip, including the top sizing inset. The
            // default non-client painter can overwrite it even without WS_CAPTION.
            // DWM still draws the outer outline, rounded corners and shadow.
            if (!PanelMode && m.Msg==0x85) // WM_NCPAINT
            {
                m.Result=IntPtr.Zero;
                return;
            }
            if (!PanelMode && m.Msg==0x86) // WM_NCACTIVATE
            {
                // Keep native activation semantics but skip the frame repaint.
                m.LParam=new IntPtr(-1);
                base.WndProc(ref m);
                return;
            }
            if (m.Msg==0x83 && !PanelMode && m.LParam!=IntPtr.Zero) // WM_NCCALCSIZE
            {
                // Both forms of the message start with the proposed outer RECT.
                // A maximized window already has its frame outside the work area.
                const int maximized=0x01000000, minimized=0x20000000;
                int top=Marshal.ReadInt32(m.LParam,sizeof(int));
                base.WndProc(ref m);
                if ((GetWindowLong(m.HWnd,StyleIndex)&(maximized|minimized))==0)
                {
                    Marshal.WriteInt32(m.LParam,sizeof(int),top);
                    m.Result=IntPtr.Zero;
                }
                return;
            }
            if (!PanelMode && arranged)
            {
                if (m.Msg==0x24 && m.LParam!=IntPtr.Zero) // WM_GETMINMAXINFO
                {
                    base.WndProc(ref m);
                    FitWorkArea(m.HWnd,m.LParam);
                    return;
                }
                if (m.Msg==hitTest)
                {
                    base.WndProc(ref m);
                    if (m.Result!=(IntPtr)1) return;
                    long xy=m.LParam.ToInt64();
                    var p=PointToClient(new Point(unchecked((short)xy),unchecked((short)(xy>>16))));
                    if (WindowState==FormWindowState.Normal && p.Y>=0 && p.Y<Ui.D(5))
                    {
                        const int top=12, topLeft=13, topRight=14;
                        int corner=Ui.D(8);
                        m.Result=(IntPtr)(p.X<corner ? topLeft : p.X>=ClientSize.Width-corner ? topRight : top);
                        return;
                    }
                    if (p.Y>=0 && p.Y<ToolbarHeight)
                    {
                        if (maximize.Bounds.Contains(p)) m.Result=(IntPtr)HitMax;
                        else if (p.X<startup.Left || (p.X<minimize.Left &&
                            CommandAt(p)==null)) m.Result=(IntPtr)2;
                    }
                    return;
                }
                // HTMAXBUTTON retains the shell's snap-layout hover target.
                if (m.Msg==ncMove) SetMaxHover(m.WParam==(IntPtr)HitMax);
                if (m.Msg==ncLeave) SetMaxHover(false);
                if ((m.Msg==ncDown || m.Msg==ncDoubleClick) && m.WParam==(IntPtr)HitMax)
                {
                    pressingMax=true;
                    Capture=true;
                    m.Result=IntPtr.Zero;
                    return;
                }
            }
            base.WndProc(ref m);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!pressingMax) ReleaseCommand(e);
            if (!pressingMax || e.Button!=MouseButtons.Left) return;
            pressingMax=false;
            Capture=false;
            if (!PanelMode && maximize.Bounds.Contains(e.Location)) maximize.PerformClick();
        }
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            if (!Capture) { pressingMax=false; SetPressed(null); }
            base.OnMouseCaptureChanged(e);
        }
    }
}
