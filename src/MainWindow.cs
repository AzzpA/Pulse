using System;
using System.Drawing;
using System.Windows.Forms;
using System.Threading;
using Timer = System.Windows.Forms.Timer;

namespace LightTask
{
    internal sealed partial class MainWindow : Form
    {
        internal readonly Meters meters = new Meters();
        internal readonly TaskGrid grid = new TaskGrid();
        internal readonly SearchField search = new SearchField();
        internal readonly ActionButton[] tabs = new ActionButton[4];
        internal readonly ActionButton endTask = new ActionButton("结束任务",Glyph.Stop) { Danger=true };
        internal readonly ActionButton pin = new ActionButton("置顶",Glyph.Pin);
        internal readonly ActionButton refresh = new ActionButton("",Glyph.Refresh) { AccessibleName="立即刷新" };
        internal readonly ActionButton speed = new ActionButton("1 秒",Glyph.Chevron);
        internal readonly ActionButton pause = new ActionButton("暂停",Glyph.Pause);
        internal readonly ActionButton group=new ActionButton("合并",Glyph.Layers) { TabIndex=15, AccessibleName="合并同名进程" };
        internal readonly ActionButton density = new ActionButton("紧凑",Glyph.None);
        internal static readonly string[] Groups = {"全部进程","应用","后台","无响应"};
        internal static readonly int[] Intervals = {500,1000,2000,5000};
        private readonly ToolTip tips = new ToolTip { InitialDelay=520, AutoPopDelay=6000, ReshowDelay=170 };
        private readonly Timer timer = new Timer { Interval=1000 };
        private readonly SystemReader reader = new SystemReader();
        private int cadence = 1000;
        private readonly Timer noticeTimer = new Timer { Interval=3500 };
        private string notice = "";
        private string statusError = "";
        private int generation;
        private bool reading, minimized, arranged, reset=true;
        private volatile bool stopping;
        internal bool Paused { get; private set; }
        internal Sample Current { get; private set; }
        private bool Narrow { get { return ClientSize.Width < Ui.D(915); } }
        private int PanelFooter { get { return ClientSize.Height-Ui.D(45); } }

        public MainWindow() : this(false,false) { }
        internal MainWindow(bool managed, bool quick)
        {
            trayManaged=managed;
            Text="Pulse";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            StartPosition=FormStartPosition.CenterScreen;
            Font=Ui.Body;
            BackColor=Ui.Surface;
            AutoScaleMode=AutoScaleMode.None;
            SetStyle(Glass.PaintStyle,true);
            var screen = Screen.FromPoint(Cursor.Position).WorkingArea;
            MinimumSize=SizeFromClientSize(new Size(Ui.D(760),Ui.D(405)));
            int chrome=ListTop+BottomMargin+grid.HeaderHeight;
            int rows=Math.Max(1,Math.Min(13,(screen.Height-Ui.D(88)-chrome)/grid.RowHeight));
            // Specify the outer size so Form does not add the standard caption
            // back when a full view creates its first native handle.
            Size=SizeFromClientSize(new Size(Math.Min(Ui.D(1112),screen.Width-Ui.D(48)),chrome+rows*grid.RowHeight));
            SuspendLayout();
            Controls.Add(meters);
            for(int i=0;i<tabs.Length;i++)
            {
                int tab=i;
                tabs[i]=new ActionButton(Groups[i],Glyph.None) { Count="", Active=i==0, TabIndex=i };
                tabs[i].Click += delegate { SelectTab(tab); };
                AddCommands(tabs[i]);
            }
            search.TabIndex = 4;
            endTask.TabIndex = 5;
            endTask.Enabled = false;
            grid.TabIndex=6; density.TabIndex=7; pin.TabIndex=8; refresh.TabIndex=9;
            speed.TabIndex=10; pause.TabIndex=11;
            Controls.AddRange(new Control[] {search,grid});
            AddCommands(endTask,theme,group,density,pin,refresh,speed,pause);
            grid.GotFocus+=delegate { SetKeyCommand(null); };
            search.Input.GotFocus+=delegate { SetKeyCommand(null); };
            theme.Click+=delegate { ShowThemes(); };
            SetHint(theme,"主题 · "+Ui.Theme.Title+"  (Ctrl + Shift + T)");
            group.Active=grid.Model.Grouped=Preferences.Get("Group",0)==1;
            int saved=Preferences.Get("Interval",1000);
            if (Array.IndexOf(Intervals,saved)>=0) SetInterval(saved);
            SetHint(group,"按进程名合并本页数据，展开后可查看单个进程  (Ctrl + G)");
            group.Click+=delegate {
                group.Active=grid.Model.Grouped=!grid.Model.Grouped;
                group.Invalidate();
                grid.Model.Expanded.Clear();
                grid.Apply(Current,true,false);
                Remember("Group",group.Active ? 1 : 0);
            };
            meters.Rank=Rank;
            meters.MarkSort(grid.Model.Sort,grid.Model.Descending);
            search.Input.TextChanged += delegate {
                grid.Model.Query=search.Input.Text;
                grid.Apply(Current,true,false);
            };
            search.Input.KeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.KeyCode == Keys.Down || e.KeyCode == Keys.Enter)
                {
                    grid.Focus(); grid.SelectRow(0,true); e.SuppressKeyPress=true;
                }
            };
            grid.Changed=SelectionChanged;
            grid.SortRequested=delegate { grid.Apply(Current,false,false); };
            grid.MenuAt=ShowMenu;
            grid.Details=delegate { if (!grid.ToggleGroup()) Details(grid.Model.Selected); };
            grid.End=delegate { EndConfirmed(grid.Model.Selected); };
            grid.Copy=delegate { CopyInfo(grid.Model.Selected); };
            endTask.Click += delegate { EndConfirmed(grid.Model.Selected); };
            pin.Click += delegate { TogglePin(); };
            density.Click += delegate {
                grid.ToggleDensity(); density.Active=grid.Compact; density.Invalidate();
                density.AccessibleName=grid.Compact ? "恢复普通行高" : "切换到紧凑行高";
            };
            pause.Click += delegate { TogglePause(); };
            speed.Click += delegate { RateMenu(); };
            refresh.Click += delegate { Request(true); };
            SetHint(refresh,"立即采样一次  (F5)");
            SetHint(speed,"更改自动刷新间隔");
            SetHint(pause,"暂停或继续刷新  (F6)");
            SetHint(pin,"窗口始终置顶  (Ctrl + T)");
            SetHint(density,"切换普通 / 紧凑行高  (Ctrl + D)");
            SetHint(tabs[1],"当前桌面可见的有标题窗口，含最小化窗口");
            SetHint(tabs[3],"按 Windows 检测到的窗口无响应状态筛选");
            tips.SetToolTip(meters,"点击卡片排序，重复点击切换升序和降序。曲线显示最近 48 次采样。\r\nCPU 按整机时间计算，内存为已用物理内存。I/O 包含文件、网络和管道读写。");
            timer.Tick += delegate {
                Request(false);
                // Prepare the hidden graph control after the small window
                // has already presented its first populated frame.
                if (PanelMode && Current!=null && !parked) meters.Prepare();
            };
            noticeTimer.Tick += delegate { noticeTimer.Stop(); notice=""; StatusChanged(); };
            InitPanel();
            InitToolbar();
            arranged=true;
            if (quick) SetPanel(true);
            else Arrange();
            ResumeLayout(false);
            Shown += delegate {
                if (parked || stopping || !Visible) return;
                if (trayManaged && receiver==null) receiver=new TrayReceiver(this);
                if (PanelMode) PositionPanel();
                else UpdateStartup(StartupSetting.Read());
                if (!grid.Focused) grid.Focus();
                timer.Start();
                if (Current==null && !reading) Request(false);
                if (trayManaged && GetForegroundWindow()!=Handle) RaiseView();
            };
        }

        private void Arrange()
        {
            if (!arranged || WindowState==FormWindowState.Minimized) return;
            if (PanelMode) { ArrangePanel(); return; }
            int w=ClientSize.Width;
            bool narrow=Narrow;
            int pad=Ui.D(narrow ? 12 : 20);
            ArrangeToolbar(w);
            int bar=Ui.D(61), tabsTop=ListTop-bar;
            PositionControl(meters,0,ToolbarHeight,w,Ui.D(98));
            int x=pad-Ui.D(narrow ? 5 : 9);
            int[] widths=narrow ? new [] {108,74,82,88} : new [] {124,94,98,104};
            for(int i=0;i<tabs.Length;i++)
            {
                int bw=Ui.D(widths[i]);
                PositionControl(tabs[i],x,tabsTop,bw,bar);
                x+=bw;
            }
            var stopBox=PositionControl(endTask,w-pad-Ui.D(108),tabsTop+Ui.D(12),Ui.D(108),Ui.D(36));
            int right=stopBox.Left-Ui.D(12);
            int sw=Math.Min(right-x-Ui.D(12),Ui.D(300));
            PositionControl(search,right-sw,tabsTop+Ui.D(11),sw,Ui.D(38));
            PositionControl(grid,Ui.D(16),ListTop,w-Ui.D(32),Math.Max(0,ClientSize.Height-ListTop-BottomMargin));
        }

        private void Rank(Column column)
        {
            grid.Model.ChangeSort(column);
            grid.Apply(Current,true,false);
            grid.Focus();
            string label=column==Column.Cpu ? "CPU" : column==Column.Memory ? "内存" :
                column==Column.Read ? "I/O 读取" : "I/O 写入";
            ShowNotice(label+(grid.Model.Descending?" · 从高到低":" · 从低到高"));
        }

        protected override void OnMove(EventArgs e)
        {
            base.OnMove(e);
            // A move can reuse the old client area without issuing WM_PAINT.
            // Coalesce a local repaint without refreshing the entire process list.
            if (arranged && !switching && Visible && WindowState!=FormWindowState.Minimized)
                search.Invalidate();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (!arranged) return;
            bool small=WindowState==FormWindowState.Minimized;
            if (small && trayManaged && !switching)
            {
                BeginInvoke((Action)Close);
                return;
            }
            if (small!=minimized)
            {
                minimized=small;
                RestartSampling();
            }
            Arrange();
        }

        private void StatusChanged()
        {
            if (PanelMode)
            {
                Invalidate(new Rectangle(0,PanelFooter,ClientSize.Width,Ui.D(45)));
                UpdatePanelStats();
            }
            else Invalidate(new Rectangle(Ui.D(100),0,Math.Max(0,startup.Left-Ui.D(100)),ToolbarHeight));
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // Overlap the first process snapshot with child creation and glass setup.
            // A direct full window waits for Shown to count its own visible title.
            if (trayManaged && PanelMode && !parked && Current==null && !reading) Request(false);
            Glass.Enable(Handle);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            // The opaque grid already paints its own glass. Avoid computing
            // and copying a second full-window gradient underneath it.
            Rectangle r=Rectangle.Intersect(ClientRectangle,grid.Bounds);
            if (!grid.Visible || r.IsEmpty || !e.ClipRectangle.IntersectsWith(r))
            {
                Glass.Paint(this,e,DrawWindow);
                return;
            }
            int w=ClientSize.Width, h=ClientSize.Height;
            Glass.Paint(this,e,DrawWindow,new Rectangle(0,0,w,r.Top));
            Glass.Paint(this,e,DrawWindow,new Rectangle(0,r.Top,r.Left,r.Height));
            Glass.Paint(this,e,DrawWindow,new Rectangle(r.Right,r.Top,w-r.Right,r.Height));
            Glass.Paint(this,e,DrawWindow,new Rectangle(0,r.Bottom,w,h-r.Bottom));
        }
        private void DrawWindow(Graphics g,Rectangle clip)
        {
            if (!arranged) return;
            if (PanelMode)
            {
                if (clip.Top>=PanelTop && clip.Bottom<=PanelFooter)
                {
                    Ui.Box(g,Ui.Line,0,clip.Top,1,clip.Height);
                    Ui.Box(g,Ui.Line,ClientSize.Width-1,clip.Top,1,clip.Height);
                    return;
                }
                PaintPanel(g);
            }
            else if (clip.Top<ToolbarHeight) PaintToolbar(g);
            DrawCommands(g,clip);
        }
        private void ShowNotice(string text)
        {
            notice=text;
            noticeTimer.Stop(); noticeTimer.Start(); StatusChanged();
        }
        private void SelectionChanged()
        {
            meters.MarkSort(grid.Model.Sort,grid.Model.Descending);
            var reason=ProcessOps.Restriction(grid.Model.Selected);
            endTask.Enabled = reason==null;
            if (endTask.Hint!=(reason ?? "结束所选进程  (Delete)"))
                SetHint(endTask,reason ?? "结束所选进程  (Delete)");
            StatusChanged();
        }
        internal void SelectTab(int tab)
        {
            for(int i=0;i<tabs.Length;i++) {
                tabs[i].Active=tab==i;
                tabs[i].Invalidate();
            }
            grid.Model.Tab=(Filter)tab;
            grid.Apply(Current,true,false);
        }
        private void TogglePause()
        {
            Paused=!Paused;
            string label=Paused ? "继续" : "暂停";
            pause.Text=PanelMode || compactToolbar!=true ? label : "";
            pause.AccessibleName=label+"刷新";
            pause.Active=Paused;
            pause.Symbol=Paused ? Glyph.Play : Glyph.Pause;
            pause.Invalidate();
            RestartSampling();
            StatusChanged();
        }
        internal void SetInterval(int ms)
        {
            cadence=ms;
            timer.Interval=ms;
            speed.Text=Format.N(ms/1000d,"0.#")+" 秒";
            speed.AccessibleName="刷新间隔 "+speed.Text;
            speed.Invalidate();
        }
        private void RestartSampling()
        {
            generation++;
            // A manual refresh while paused is relative to the displayed sample.
            // On resume, exclude the unobserved interval from automatic rates.
            if (!Paused) reset=true;
            timer.Stop();
            if (Paused || minimized || stopping || parked) return;
            timer.Start();
            Request(false);
        }
        private void Request(bool forced)
        {
            if (reading || stopping || parked || minimized || (Paused && !forced)) return;
            reading=true;
            int id=generation;
            bool fresh=reset;
            ThreadPool.QueueUserWorkItem(delegate {
                Sample sample=null;
                string error=null;
                try
                {
                    lock(reader)
                    {
                        if (stopping) return;
                        if (fresh) reader.Reset();
                        sample=reader.Read();
                    }
                }
                catch (Exception ex) { error=ex.Message; }
                if (stopping) return;
                try {
                    BeginInvoke((Action)delegate {
                        reading=false;
                        if (stopping) return;
                        if (id!=generation)
                        {
                            if (parked) reader.ReleaseSnapshot();
                            else Request(false);
                            return;
                        }
                        statusError=error ?? "";
                        grid.ErrorText=statusError;
                        if (sample==null) { reset=true; grid.Invalidate(); StatusChanged(); return; }
                        reset=false;
                        if (!Paused)
                        {
                            // Show live deltas quickly even with a 5 s steady-state interval.
                            int due = fresh ? 350 : cadence;
                            if (timer.Interval!=due) timer.Interval=due;
                        }
                        Current=sample;
                        meters.Push(sample,fresh);
                        int[] totals={sample.Rows.Count,sample.Apps,sample.Rows.Count-sample.Apps,sample.Hung};
                        for (int i=0;i<tabs.Length;i++)
                        {
                            string num=totals[i].ToString();
                            if (tabs[i].Count!=num)
                            {
                                tabs[i].Count=num;
                                tabs[i].AccessibleName=Groups[i]+" "+num;
                                tabs[i].Invalidate();
                            }
                        }
                        grid.Apply(sample,false,!forced && grid.IsInteracting);
                    });
                }
                catch (InvalidOperationException) { /* Closing the window. */ }
            });
        }
        protected override bool ProcessCmdKey(ref Message msg, Keys k)
        {
            if (HandleCommandKey(k)) return true;
            if (k>=(Keys.Control|Keys.D1) && k<=(Keys.Control|Keys.D8))
            {
                grid.SortBy((Column)((int)(k & Keys.KeyCode)-(int)Keys.D1)); return true;
            }
            switch(k)
            {
                case Keys.Control|Keys.G: group.PerformClick(); return true;
                case Keys.Control|Keys.Shift|Keys.T: theme.PerformClick(); return true;
                case Keys.Control|Keys.F: search.Input.Focus(); search.Input.SelectAll(); return true;
                case Keys.Control|Keys.T: pin.PerformClick(); return true;
                case Keys.Control|Keys.D: if (!PanelMode) density.PerformClick(); return true;
                case Keys.F5: Request(true); return true;
                case Keys.F6: TogglePause(); return true;
                case Keys.Escape:
                    if (PanelMode) { DismissPanel(); return true; }
                    if (search.Input.TextLength>0) search.Input.Clear();
                    else grid.SelectRow(-1,false);
                    grid.Focus(); return true;
            }
            return base.ProcessCmdKey(ref msg,k);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !stopping)
            {
                stopping=true;
                if (receiver!=null) receiver.Dispose();
                ReleaseTaskbar();
                awayTimer.Dispose();
                if (idleTimer!=null) idleTimer.Dispose();
                timer.Dispose();
                noticeTimer.Dispose();
                tips.Dispose();
                foreach (var command in commands) command.Dispose();
                lock(reader) reader.Dispose();
                Glass.Release();
            }
            base.Dispose(disposing);
        }
    }
}
