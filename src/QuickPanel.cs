using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LightTask
{
    internal sealed partial class MainWindow
    {
        // Keep a single tray command channel, independent of window style.
        private sealed class TrayReceiver : NativeWindow, IDisposable
        {
            private readonly MainWindow view;
            public TrayReceiver(MainWindow owner)
            {
                view=owner;
                CreateHandle(new CreateParams { Parent=(IntPtr)(-3), Caption="LightTask.WindowChannel" });
                ProcessOps.TrayPid=TrayHost.Attach(Handle);
            }
            protected override void WndProc(ref Message m)
            {
                if (m.Msg==TrayHost.Command)
                {
                    view.lastDelivery=m.LParam.ToInt32();
                    view.HandleTrayRequest(m.WParam.ToInt32());
                    return;
                }
                if (m.Msg==0x10) { view.BeginInvoke((Action)view.Close); return; }
                base.WndProc(ref m);
            }
            public void Dispose() { if (Handle!=IntPtr.Zero) DestroyHandle(); }
        }
        private TrayReceiver receiver;
        private readonly bool trayManaged;
        private bool switching, keepOpen, fullPinned;
        private Rectangle previousBounds;
        internal readonly ActionButton cpuRank=new ActionButton("CPU —",Glyph.Chip);
        internal readonly ActionButton ramRank=new ActionButton("内存 —",Glyph.Ram);
        internal readonly ActionButton expand = new ActionButton("完整窗口",Glyph.Arrow) { TabIndex=12 };
        private readonly ActionButton dismiss = new ActionButton("",Glyph.X) { TabIndex=13, AccessibleName="收起面板" };
        private readonly Timer awayTimer = new Timer { Interval=165 };
        internal bool PanelMode { get; private set; }
        private int PanelTop { get { return Ui.D(139); } }

        [DllImport("user32.dll")] private static extern bool RedrawWindow(IntPtr hwnd,IntPtr rect,IntPtr region,uint flags);
        [DllImport("user32.dll",EntryPoint="GetWindowLongW")] private static extern int GetWindowLong(IntPtr h,int index);
        [DllImport("user32.dll",EntryPoint="SetWindowLongW")] private static extern int SetWindowLong(IntPtr h,int index,int value);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] private static extern bool IsWindowEnabled(IntPtr window);
        [DllImport("user32.dll")] private static extern IntPtr GetLastActivePopup(IntPtr window);

        private void InitPanel()
        {
            expand.Visible=dismiss.Visible=cpuRank.Visible=ramRank.Visible=false;
            cpuRank.Font=ramRank.Font=Ui.Body;
            AddCommands(cpuRank,ramRank,expand,dismiss);
            cpuRank.Click+=delegate { Rank(Column.Cpu); };
            ramRank.Click+=delegate { Rank(Column.Memory); };
            SetHint(cpuRank,"按 CPU 排序，再点切换升降序");
            SetHint(ramRank,"按内存排序，再点切换升降序");
            expand.Click+=delegate { SetPanel(false); };
            dismiss.Click+=delegate { DismissPanel(); };
            SetHint(dismiss,"收起面板  (Esc)");
            SetHint(expand,"查看 I/O、线程和资源曲线");
            Activated+=delegate { awayTimer.Stop(); };
            Deactivate+=delegate {
                if (PanelMode && !parked && !keepOpen && !switching && !stopping) awayTimer.Start();
            };
            awayTimer.Tick+=delegate {
                if (!PanelMode || switching || stopping || keepOpen || !Visible) { awayTimer.Stop(); return; }
                // Let mouse-up at the taskbar reach the tray before dismissing.
                if (GetAsyncKeyState(1)<0 || GetAsyncKeyState(2)<0) return;
                if (!IsWindowEnabled(Handle)) return;
                awayTimer.Stop();
                int pid;
                IntPtr front=GetForegroundWindow();
                SystemReader.GetWindowThreadProcessId(front,out pid);
                if (front!=Handle && pid!=ProcessOps.Self) DismissPanel();
            };
        }

        [ComImport,Guid("56FDF344-FD6D-11D0-958A-006097C9A090")]
        private class ShellTaskbar { }
        [ComImport,Guid("56FDF342-FD6D-11D0-958A-006097C9A090"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ITaskbarList
        {
            void HrInit();
            void AddTab(IntPtr hwnd);
            void DeleteTab(IntPtr hwnd);
        }
        private ITaskbarList taskbar;
        private bool taskbarUpdatePending;
        private void QueueTaskButton()
        {
            if (taskbarUpdatePending) return;
            taskbarUpdatePending=true;
            BeginInvoke((Action)SetTaskButton);
        }
        private void SetTaskButton()
        {
            taskbarUpdatePending=false;
            if (stopping || !IsHandleCreated || !Visible) return;
            try
            {
                if (taskbar==null)
                {
                    taskbar=(ITaskbarList)new ShellTaskbar();
                    taskbar.HrInit();
                }
                if (PanelMode) taskbar.DeleteTab(Handle);
                else taskbar.AddTab(Handle);
            }
            catch (COMException)
            {
                ReleaseTaskbar();
                // Older or restarting shells may require a visibility notification.
                SetWindowPos(Handle,IntPtr.Zero,0,0,0,0,0x97);
                SetWindowPos(Handle,IntPtr.Zero,0,0,0,0,0x57);
            }
        }
        private void ReleaseTaskbar()
        {
            if (taskbar==null) return;
            Marshal.ReleaseComObject(taskbar);
            taskbar=null;
        }

        private const int AppWindow=0x40000,ToolWindow=0x80,WindowEdge=0x100;
        private const int StyleIndex=-16,ExStyleIndex=-20;
        private const int Frame=0x00CF0000, Caption=0x00C00000, Popup=unchecked((int)0x80000000);
        private int FrameStyle(int style)
        {
            // Leave the sizing frame, system menu and minimize/maximize styles.
            // The shared glass toolbar takes the place of the standard caption.
            return PanelMode ? (style & ~Frame)|Popup : ((style & ~Popup)|Frame)&~Caption;
        }
        private int FrameExtras(int style)
        {
            return PanelMode ? (style & ~(AppWindow|WindowEdge))|ToolWindow :
                (style & ~ToolWindow)|WindowEdge|(ShowInTaskbar ? AppWindow : 0);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp=base.CreateParams;
                // Use the extended styles in-place. Setting Form.ShowInTaskbar
                // recreates the HWND and every child, including the native edit.
                cp.Style=FrameStyle(cp.Style);
                cp.ExStyle=FrameExtras(cp.ExStyle);
                return cp;
            }
        }

        private void SetLayoutBounds(Rectangle rect)
        {
            if (!IsHandleCreated || !switching) { Bounds=rect; return; }
            IntPtr h=Handle;
            SetWindowLong(h,StyleIndex,FrameStyle(GetWindowLong(h,StyleIndex)));
            SetWindowLong(h,ExStyleIndex,FrameExtras(GetWindowLong(h,ExStyleIndex)));
            // Apply the new non-client frame and final bounds in one window move.
            const uint frameChanged=0x20,noZOrder=0x04,noActivate=0x10,noCopyBits=0x100,noRedraw=0x08;
            const uint flags=frameChanged|noZOrder|noActivate|noCopyBits|noRedraw;
            if (!SetWindowPos(h,IntPtr.Zero,rect.X,rect.Y,rect.Width,rect.Height,flags))
            {
                UpdateStyles();
                Bounds=rect;
            }
        }

        [DllImport("user32.dll")] private static extern IntPtr BeginDeferWindowPos(int count);
        [DllImport("user32.dll")] private static extern IntPtr DeferWindowPos(IntPtr batch,IntPtr h,IntPtr after,int x,int y,int width,int height,uint flags);
        [DllImport("user32.dll")] private static extern bool EndDeferWindowPos(IntPtr batch);
        private IntPtr batch;
        private Rectangle PositionControl(Control control,int x,int y,int width,int height)
        {
            var rect=new Rectangle(x,y,width,height);
            if (control.Bounds==rect) return rect;
            if (batch!=IntPtr.Zero && control.IsHandleCreated)
            {
                const uint noZOrder=4,noRedraw=8,noActivate=0x10,noCopy=0x100;
                batch=DeferWindowPos(batch,control.Handle,IntPtr.Zero,x,y,width,height,noZOrder|noRedraw|noActivate|noCopy);
            }
            else control.Bounds=rect;
            return rect;
        }

        private void ArrangeTransition(bool visible)
        {
            // All direct children move together. Controls still receive WM_SIZE,
            // so the nested native editor and scroll bar can resize normally.
            if (visible) batch=BeginDeferWindowPos(Controls.Count);
            bool deferred=batch!=IntPtr.Zero;
            try { Arrange(); }
            finally
            {
                IntPtr handle=batch;
                batch=IntPtr.Zero;
                if (deferred && (handle==IntPtr.Zero || !EndDeferWindowPos(handle))) Arrange();
            }
        }

        private void TogglePin()
        {
            if (PanelMode) { keepOpen=!keepOpen; pin.Active=keepOpen; }
            else { TopMost=!TopMost; fullPinned=TopMost; pin.Active=fullPinned; }
            pin.AccessibleName=pin.Active ? (PanelMode?"取消固定":"取消置顶") : (PanelMode?"固定":"置顶");
            pin.Invalidate();
        }

        internal static Rectangle Place(Rectangle work,int header,int row,int margin,int width)
        {
            int w=Math.Max(1,Math.Min(width,work.Width-2*margin));
            int rows=Math.Max(1,Math.Min(10,(work.Height-header-2*margin)/row));
            int h=Math.Max(1,Math.Min(header+rows*row,work.Height-2*margin));
            return new Rectangle(work.Right-margin-w,work.Bottom-margin-h,w,h);
        }
        private void PositionPanel()
        {
            if (!PanelMode) return;
            var area=Screen.FromPoint(Cursor.Position).WorkingArea;
            SetLayoutBounds(Place(area,PanelTop+grid.HeaderHeight+Ui.D(45),grid.RowHeight,Ui.D(12),Ui.D(492)));
        }

        internal void SetPanel(bool panel)
        {
            awayTimer.Stop();
            if (panel==PanelMode)
            {
                if (panel) PositionPanel();
                RaiseView();
                return;
            }
            switching=true;
            ClearCommands();
            bool visible=Visible && IsHandleCreated;
            arranged=false;
            SuspendLayout();
            try
            {
                if (WindowState!=FormWindowState.Normal) WindowState=FormWindowState.Normal;
                if (panel) { previousBounds=Bounds; fullPinned=TopMost; }
                PanelMode=panel;
                MinimumSize=Size.Empty;
                StartPosition=FormStartPosition.Manual;
                TopMost=panel || fullPinned;
                grid.SetPanelMode(panel);
                meters.Visible=density.Visible=!panel;
                SetToolbarMode(panel);
                expand.Visible=dismiss.Visible=cpuRank.Visible=ramRank.Visible=panel;
                if (panel) UpdatePanelStats();
                pin.Active=panel ? keepOpen : fullPinned;
                pin.AccessibleName=pin.Active ? (panel?"取消固定":"取消置顶") : (panel?"固定":"置顶");
                SetHint(pin,panel ? "点击其他窗口时保持面板展开  (Ctrl + T)" : "窗口始终置顶  (Ctrl + T)");
                if (panel) PositionPanel();
                else
                {
                    var work=Screen.FromPoint(Cursor.Position).WorkingArea;
                    int width=Math.Min(previousBounds.Width,work.Width-Ui.D(28));
                    int height=Math.Min(previousBounds.Height,work.Height-Ui.D(28));
                    int x=work.Left+(work.Width-width)/2, y=work.Top+(work.Height-height)/2;
                    SetLayoutBounds(new Rectangle(x,y,width,height));
                    MinimumSize=SizeFromClientSize(new Size(Ui.D(760),Ui.D(405)));
                }
            }
            finally
            {
                switching=false;
                arranged=true;
                try { ArrangeTransition(visible); }
                finally { ResumeLayout(false); }
            }
            if (visible)
            {
                if (GetForegroundWindow()!=Handle) RaiseView();
                if (!grid.Focused) grid.Focus();
                // Present the new frame before Explorer starts creating the taskbar thumbnail.
                const uint paintNow=0x01 | 0x80 | 0x100 | 0x400; // invalidate, children, update now, frame
                RedrawWindow(Handle,IntPtr.Zero,IntPtr.Zero,paintNow);
                QueueTaskButton();
            }
        }
        private void RaiseView()
        {
            if (!Visible || !IsHandleCreated) return;
            if (WindowState==FormWindowState.Minimized) WindowState=FormWindowState.Normal;
            Activate();
            TrayHost.SetForegroundWindow(Handle);
        }
        private void HandleTrayRequest(int cmd)
        {
            if (stopping || IsDisposed || (cmd!=TrayHost.Full && cmd!=TrayHost.Panel && cmd!=TrayHost.Toggle)) return;
            if (!IsWindowEnabled(Handle))
            {
                TrayHost.SetForegroundWindow(GetLastActivePopup(Handle));
                return;
            }
            if (parked) ShowPrepared(cmd==TrayHost.Full);
            else if (cmd==TrayHost.Toggle && PanelMode) DismissPanel();
            else SetPanel(cmd!=TrayHost.Full);
        }

        private void ArrangePanel()
        {
            int w=ClientSize.Width;
            int pad=Ui.D(13);
            var closeBox=PositionControl(dismiss,w-Ui.D(42),Ui.D(10),Ui.D(31),Ui.D(31));
            var expandBox=PositionControl(expand,closeBox.Left-Ui.D(108),Ui.D(10),Ui.D(102),Ui.D(31));
            var themeBox=PositionControl(theme,expandBox.Left-Ui.D(35),Ui.D(10),Ui.D(33),Ui.D(31));
            int start=Ui.D(99), region=Math.Max(2,themeBox.Left-start);
            PositionControl(cpuRank,start,Ui.D(10),region/2,Ui.D(31));
            PositionControl(ramRank,start+region/2,Ui.D(10),region-region/2,Ui.D(31));
            var stopBox=PositionControl(endTask,w-pad-Ui.D(106),Ui.D(53),Ui.D(106),Ui.D(35));
            PositionControl(search,pad,Ui.D(52),stopBox.Left-pad-Ui.D(10),Ui.D(37));
            int span=w-2*pad;
            int[] slots={0,29,50,74,100};
            for(int i=0;i<4;i++)
            {
                int first=span*slots[i]/100;
                PositionControl(tabs[i],pad+first,Ui.D(93),span*slots[i+1]/100-first,PanelTop-Ui.D(93));
            }
            PositionControl(grid,pad,PanelTop,w-2*pad,Math.Max(0,PanelFooter-PanelTop));
            int cursor=w-Ui.D(8), y=PanelFooter+Ui.D(7);
            Action<ActionButton,int> place=delegate(ActionButton b,int bw) {
                cursor-=Ui.D(bw);
                PositionControl(b,cursor,y,Ui.D(bw),Ui.D(31));
                cursor-=Ui.D(3);
            };
            place(pause,68);
            place(speed,75);
            place(refresh,32);
            place(pin,64);
            place(group,64);
        }

        private void UpdatePanelStats()
        {
            UpdateRankButton(cpuRank,Column.Cpu,Glyph.Chip);
            UpdateRankButton(ramRank,Column.Memory,Glyph.Ram);
            cpuRank.Text="CPU "+(Current==null?"—":Format.Percent(Current.Cpu));
            ramRank.Text="内存 "+(Current==null?"—":Format.Percent(Current.Memory));
            cpuRank.AccessibleName=cpuRank.Text+"，按 CPU 排序";
            ramRank.AccessibleName=ramRank.Text+"，按内存排序";
        }

        private void UpdateRankButton(ActionButton button,Column column,Glyph icon)
        {
            bool active=grid.Model.Sort==column;
            Glyph symbol=active ? (grid.Model.Descending?Glyph.SortDown:Glyph.SortUp) : icon;
            if (button.Symbol==symbol && button.Active==active) return;
            button.Symbol=symbol;
            button.Active=active;
            button.Invalidate();
        }

        private void PaintPanel(Graphics g)
        {
            using (var line=new Pen(Ui.Line)) g.DrawRectangle(line,0,0,ClientSize.Width-1,ClientSize.Height-1);
            if (Icon!=null) g.DrawIcon(Icon,new Rectangle(Ui.D(15),Ui.D(15),Ui.D(21),Ui.D(21)));
            Ui.Text(g,"Pulse",Ui.Strong,Ui.Ink,new Rectangle(Ui.D(43),0,Ui.D(50),Ui.D(51)));
            Ui.Box(g,Ui.Line,Ui.D(95),Ui.D(16),1,Ui.D(19));
            var color=statusError!="" ? Ui.Red : Paused ? Ui.Amber : Ui.Green;
            g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var brush=new SolidBrush(color)) g.FillEllipse(brush,Ui.D(17),PanelFooter+Ui.D(19),Ui.D(7),Ui.D(7));
            string label=Current==null ? "正在读取" : (Paused ? "已暂停" : "实时更新")+"  "+Current.When.ToString("HH:mm:ss");
            var r=grid.Model.Selected;
            if (r!=null && r.IsGroup) label=r.Members.Count+" 个 · 双击"+(grid.Model.Expanded.Contains(r.Name) ? "收起" : "展开");
            else if (r!=null) label="PID "+r.Pid+"  "+(ProcessOps.Restriction(r) ?? r.Name);
            if (notice!="") label=notice;
            if (statusError!="") label=statusError;
            Ui.Text(g,label,Ui.Small,statusError!=""?Ui.Red:Ui.Muted,new Rectangle(Ui.D(32),PanelFooter,group.Left-Ui.D(37),Ui.D(45)));
        }
    }
}
