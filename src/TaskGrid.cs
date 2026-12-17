using System;
using System.Drawing;
using System.Windows.Forms;

namespace LightTask
{
    internal sealed class TaskGrid : Control
    {
        private static readonly string[] Names = { "进程名称","PID","类型","CPU","内存","读取","写入","线程" };
        private static readonly int[] Sizes = {0, 82, 98, 108, 138, 120, 120, 84};
        private static readonly int[] SmallSizes = {0, 72, 78, 86, 111, 101, 101, 0};
        private static readonly int[] PanelSizes = {0, 62, 0, 78, 110, 0, 0, 0};
        private readonly int[] columns = new int[9];
        private readonly VScrollBar scroll;
        private readonly AppIcons icons;
        private readonly int head = Ui.D(37);
        private int line = Ui.D(36);
        private int hovered = -1, hotHeader = -1;
        private int wheel;
        private long lastMove;
        private bool loaded, compact;
        private static Color Selected {get {return Color.FromArgb(Ui.Theme.Light?38:56,Ui.Accent);}}
        private static Color RowLine {get {return Color.FromArgb(23,Ui.Ink);}}
        private int ArrowWidth {get {return Ui.D(PanelMode ? 26 : 34);}}
        public void SetTheme()
        {
            BackColor=Ui.Surface;
            Glass.StyleWidget(scroll,true);
            Invalidate();
        }
        internal bool ToggleGroup()
        {
            if (!Model.ToggleSelected()) return false;
            Arrange();
            if (Model.Expanded.Contains(Model.Selected.Name) && VisibleRows>1 &&
                Model.SelectionIndex>=scroll.Value+VisibleRows-1) scroll.Value=Math.Min(LastOffset,scroll.Value+1);
            RevealSelection();
            UpdateState();
            return true;
        }
        public readonly TaskList Model = new TaskList();
        public Action Changed, Details, End, Copy;
        public Action<Point> MenuAt;
        public string ErrorText = "";
        public bool Compact { get { return compact; } }
        public bool PanelMode { get; private set; }
        public int RowHeight { get { return line; } }
        public int HeaderHeight { get { return head; } }
        public void SetPanelMode(bool panel)
        {
            PanelMode=panel;
            Arrange();
            Invalidate();
        }
        public bool IsInteracting { get { return Capture || EnvironmentTick() - lastMove < 1350; } }
        private static long EnvironmentTick()
        {
            return (long)(System.Diagnostics.Stopwatch.GetTimestamp() * (1000d / System.Diagnostics.Stopwatch.Frequency));
        }

        public TaskGrid()
        {
            SetStyle(Glass.PaintStyle,true);
            SetStyle(ControlStyles.Selectable,true);
            TabStop = true;
            BackColor = Ui.Surface;
            AccessibleName = "进程列表";
            AccessibleRole = AccessibleRole.Table;
            scroll = new VScrollBar { TabStop=false, SmallChange=1 };
            Glass.NativeWidget(scroll);
            scroll.ValueChanged += delegate { Invalidate(); };
            scroll.Scroll += delegate { lastMove = EnvironmentTick(); };
            Controls.Add(scroll);
            icons = new AppIcons(this,Ui.D(18));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && icons!=null) icons.Dispose();
            base.Dispose(disposing);
        }

        public void ToggleDensity()
        {
            compact=!compact;
            line=Ui.D(compact ? 28 : 36);
            Arrange();
            RevealSelection();
            Invalidate();
        }

        public void Apply(Sample sample, bool reset, bool keepOrder)
        {
            loaded = sample != null;
            Model.Refresh(sample,keepOrder);
            if (reset) { scroll.Value=0; Model.Select(-1); }
            Arrange();
            UpdateState();
        }

        private void UpdateState()
        {
            AccessibleDescription = Model.Selected == null ? "共 " + Model.Matches + " 个进程" : Format.Info(Model.Selected);
            if (Changed!=null) Changed();
            Invalidate();
        }

        private int VisibleRows { get { return Math.Max(1,(Height-head)/line); } }
        private int LastOffset { get { return Math.Max(0, Model.Items.Count-VisibleRows); } }
        private void Arrange()
        {
            if (scroll==null) return;
            int max = LastOffset;
            if (scroll.Value>max) scroll.Value=max;
            scroll.Maximum=Math.Max(0,Model.Items.Count-1);
            scroll.LargeChange=VisibleRows;
            int sw=Math.Min(Ui.D(12),SystemInformation.VerticalScrollBarWidth);
            scroll.SetBounds(Width-sw-2,head+1,sw,Math.Max(0,Height-head-Ui.D(9)));
            scroll.Visible = max>0;
            // Reserve the same gutter when filtering hides the scrollbar.
            columns[8] = Width-sw;
            bool narrow = Width<Ui.D(925);
            var sizes = PanelMode ? PanelSizes : narrow ? SmallSizes : Sizes;
            double extra = Math.Max(0,(Width/Ui.Scale-1100)*0.076);
            for (int i=7;i>0;i--) columns[i]=columns[i+1]-Ui.D(sizes[i]+extra);
            columns[0]=0;
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); Arrange(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        internal void IconReady(TaskRow item)
        {
            if (!Visible) return;
            for (int y=head,i=scroll.Value; y<Height && i<Model.Items.Count; y+=line,i++)
            {
                var r=Model.Items[i];
                var source=r.IsGroup ? r.Members[0] : r;
                if (source.Pid!=item.Pid || source.Start!=item.Start) continue;
                // Only the icon gutter changed. A process may appear twice
                // when its group is expanded.
                Invalidate(new Rectangle(0,y,ArrowWidth+Ui.D(32),line));
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Glass.Paint(this,e,DrawGrid);
        }

        private void DrawGrid(Graphics g,Rectangle clip)
        {
            Ui.Round(g,ClientRectangle,Ui.D(15),Color.FromArgb(Ui.Theme.Light?149:61,Ui.Surface),Ui.Line);
            if (clip.Top<head)
            {
                var save=g.Save();
                g.IntersectClip(new Rectangle(0,0,Width,head));
                Ui.Round(g,ClientRectangle,Ui.D(15),Color.FromArgb(Ui.Theme.Light?15:25,Ui.Ink),Color.Empty);
                g.Restore(save);
                Ui.Box(g,Ui.Line,1,head-1,Width-2,1);
                for(int i=0;i<8;i++)
                {
                    int x=columns[i], w=columns[i+1]-x;
                    if (w<=0) continue;
                    bool sorted = Model.Sort==(Column)i;
                    if (i==hotHeader) Ui.Round(g,new Rectangle(x+2,2,w-4,head-5),Ui.D(9),Ui.Hover,Color.Empty);
                    int tw=Ui.Width(g,Names[i],Ui.Small);
                    int tx = i==0 ? Ui.D(PanelMode ? 15 : 22) : i==2 ? x+(w-tw)/2 : x+w-Ui.D(13)-tw;
                    if (sorted)
                    {
                        int side=Ui.D(14);
                        Ui.DrawGlyph(g,Model.Descending?Glyph.SortDown:Glyph.SortUp,Ui.Accent,
                            i==0 ? tx+tw+Ui.D(5) : tx-side-Ui.D(4),(head-side)/2,side);
                    }
                    Ui.Text(g,Names[i],Ui.Small,sorted ? Ui.Accent : Ui.Muted,new Rectangle(tx,0,tw+2,head));
                }
            }
            if (Model.Items.Count==0)
            {
                string empty = !loaded ? (ErrorText.Length == 0 ? "正在读取进程…" : ErrorText) :
                    Model.Query.Trim().Length!=0 ? "没有匹配的进程，按 Esc 清空搜索" :
                    Model.Tab==Filter.Hung ? "当前没有检测到无响应的窗口" : "此分类下没有进程";
                Ui.Text(g,empty,Ui.Body,Ui.Muted,new Rectangle(Ui.D(20),head,Width-Ui.D(40),Height-head),TextFormatFlags.HorizontalCenter);
                return;
            }
            int start=scroll.Value;
            for(int y=head,j=start; j<Model.Items.Count && y<Height; y+=line,j++)
            {
                if (y+line<=clip.Top || y>=clip.Bottom) continue;
                DrawItem(g, Model.Items[j],j,y,clip.Right);
            }
        }

        private void DrawItem(Graphics g, TaskRow r, int index, int y,int clipRight)
        {
            int full=columns[8], pad=Ui.D(13);
            bool sel = index==Model.SelectionIndex;
            if (sel || hovered==index)
                Ui.Round(g,new Rectangle(Ui.D(3),y+1,full-Ui.D(3),line-2),Ui.D(9),sel ? Selected : Ui.Hover,Color.Empty);
            if (y+line<Height-2) Ui.Box(g,RowLine,Ui.D(12),y+line-1,full-Ui.D(16),1);
            if (sel)
            {
                Ui.Round(g,new Rectangle(Ui.D(4),y+Ui.D(6),Ui.D(3),line-Ui.D(12)),Ui.D(1.5),Ui.Accent,Color.Empty);
                if (Focused && ShowFocusCues) Ui.Round(g,new Rectangle(Ui.D(3),y+1,full-Ui.D(3),line-2),Ui.D(9),Color.Empty,Ui.Accent);
            }
            int icon=Ui.D(18), x=Ui.D(PanelMode ? 15 : 22), iconY=y+(line-icon)/2;
            if (Model.Grouped)
            {
                x=ArrowWidth;
                if (r.IsGroup)
                {
                    int side=Ui.D(15);
                    Ui.DrawGlyph(g,Model.Expanded.Contains(r.Name) ? Glyph.Chevron : Glyph.Right,Ui.Accent,
                        x-side-Ui.D(4),y+(line-side)/2,side);
                }
                else if (Model.Expanded.Contains(r.Name))
                {
                    Ui.Box(g,Ui.Line,x,y,1,line);
                    x+=Ui.D(12);
                }
            }
            var bmp=icons.Get(r.IsGroup ? r.Members[0] : r);
            if (bmp!=null) g.DrawImage(bmp,x,iconY,icon,icon);
            else Ui.DrawGlyph(g,Glyph.App,Ui.Faint,x,iconY,icon);
            x+=icon+Ui.D(11);
            if (clipRight<=x) return;
            int avail=columns[1]-x-Ui.D(4);
            var nameFont = compact ? Ui.Small : r.IsGroup ? Ui.Strong : Ui.Body;
            if (PanelMode && r.Hung)
            {
                int tag=Ui.D(54);
                avail-=tag;
                Ui.Text(g,"无响应",Ui.Small,Ui.Red,new Rectangle(x+avail,y,tag,line),TextFormatFlags.Right);
            }
            if (r.HasWindow && !string.IsNullOrWhiteSpace(r.Title))
            {
                int n=Ui.Width(g,r.Name,nameFont)+Ui.D(14);
                if (avail-n>Ui.D(48))
                {
                    Ui.Text(g,r.Title,Ui.Small,Ui.Faint,new Rectangle(x+n,y,avail-n,line));
                    avail=n-Ui.D(9);
                }
            }
            Ui.Text(g,r.Name,nameFont,PanelMode && r.Hung ? Ui.Red : Ui.Ink,new Rectangle(x,y,avail,line));
            if (clipRight<=columns[1]) return;
            var numeric=compact ? Ui.Small : Ui.Numeral;
            if (r.IsGroup)
            {
                var countBox=new Rectangle(columns[1]+Ui.D(2),y+(line-Ui.D(21))/2,columns[2]-columns[1]-pad-Ui.D(2),Ui.D(21));
                Ui.Round(g,countBox,Ui.D(7),Color.FromArgb(29,Ui.Accent),Color.Empty);
                Ui.Text(g,r.Members.Count+" 个",Ui.Small,Ui.Accent,countBox,TextFormatFlags.HorizontalCenter);
            }
            else Ui.Text(g,r.Pid.ToString(),numeric,Ui.Muted,new Rectangle(columns[1],y,columns[2]-columns[1]-pad,line),TextFormatFlags.Right);
            var kindArea = new Rectangle(columns[2],y,columns[3]-columns[2],line);
            if (r.HasWindow && !PanelMode)
            {
                int bw=Ui.D(r.Hung ? 62 : 48), bh = Ui.D(21);
                Ui.Round(g,new Rectangle(kindArea.X+(kindArea.Width-bw)/2,y+(line-bh)/2,bw,bh),Ui.D(5),
                    Color.FromArgb(35,r.Hung?Ui.Red:Ui.Green),Color.Empty);
            }
            Ui.Text(g,Format.Kind(r),Ui.Small,r.Hung ? Ui.Red : r.HasWindow ? Ui.Green : Ui.Faint,kindArea,TextFormatFlags.HorizontalCenter);
            for (int i=3;i<=7;i++)
            {
                int w=columns[i+1]-columns[i];
                if (w==0) continue;
                string value;
                Color color = Ui.Ink;
                double fraction = 0;
                switch (i)
                {
                    case 3:
                        value=Format.Percent(r.Cpu); fraction=r.Cpu/Model.TopCpu;
                        if (r.Cpu<=0) color=Ui.Faint; break;
                    case 4:
                        value=Format.Ram(r.Working); fraction=r.Working/Model.TopMemory; break;
                    case 5: value=Format.Rate(r.Read); if (r.Read<=0) color=Ui.Faint; break;
                    case 6: value=Format.Rate(r.Write); if (r.Write<=0) color=Ui.Faint; break;
                    default: value=r.Threads.ToString(); color=Ui.Muted; break;
                }
                if (fraction>=0.01)
                {
                    int bar=(int)((w-Ui.D(12))*fraction);
                    int bh=Ui.D(compact ? 20 : 25);
                    int left=columns[i]+Ui.D(6);
                    Color shade=Color.FromArgb(Ui.Theme.Light?33:46,i==3 ? Ui.Blue : Ui.Accent);
                    Ui.Round(g,new Rectangle(left,y+(line-bh)/2,Math.Max(3,bar),bh),Ui.D(4),shade,Color.Empty);
                }
                Ui.Text(g,value,numeric,color,new Rectangle(columns[i]+1,y,w-pad-1,line),TextFormatFlags.Right);
            }
        }

        private int IndexAt(int y)
        {
            int i = (y-head)/line + scroll.Value;
            return y>=head && y<Height && i<Model.Items.Count ? i : -1;
        }
        private int ColumnAt(int x)
        {
            if (x>=0) for (int i=0;i<8;i++) if (x<columns[i+1]) return i;
            return -1;
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int hit = IndexAt(e.Y), h=e.Y<head ? ColumnAt(e.X) : -1;
            lastMove = EnvironmentTick();
            Cursor = h>=0 || (hit>=0 && Model.Items[hit].IsGroup && e.X<ArrowWidth) ? Cursors.Hand : Cursors.Default;
            if (hit!=hovered || hotHeader!=h)
            {
                hovered=hit; hotHeader=h;
                Invalidate();
            }
        }
        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hovered=hotHeader=-1;
            Invalidate();
        }
        public void SortBy(Column c)
        {
            Model.ChangeSort(c);
            if (SortRequested!=null) SortRequested();
            scroll.Value=0;
        }
        public Action SortRequested;
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            lastMove=EnvironmentTick();
            if (e.Y<head)
            {
                int col=ColumnAt(e.X);
                if (col>=0 && e.Button==MouseButtons.Left) SortBy((Column)col);
                return;
            }
            SelectRow(IndexAt(e.Y),false);
            if(e.Button==MouseButtons.Left && e.Clicks==1 && e.X<ArrowWidth) ToggleGroup();
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button==MouseButtons.Right && Model.Selected!=null && IndexAt(e.Y)==Model.SelectionIndex)
                MenuAt(e.Location);
        }
        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button==MouseButtons.Left && Model.Selected!=null && e.Y>=head && (!Model.Selected.IsGroup || e.X>=ArrowWidth)) Details();
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            lastMove=EnvironmentTick();
            wheel+=e.Delta;
            int amount=SystemInformation.MouseWheelScrollLines;
            if (amount<0) amount=VisibleRows;
            int jump=wheel/120;
            wheel%=120;
            scroll.Value=Math.Max(0,Math.Min(LastOffset,scroll.Value-jump*amount));
            hovered=IndexAt(e.Y);
            base.OnMouseWheel(e);
        }

        private void RevealSelection()
        {
            int i=Model.SelectionIndex;
            if (i<0) return;
            if (i<scroll.Value) scroll.Value=i;
            if (i>=scroll.Value+VisibleRows) scroll.Value=Math.Min(LastOffset,i-VisibleRows+1);
        }
        public void SelectRow(int i, bool reveal)
        {
            Model.Select(i);
            if (reveal) RevealSelection();
            UpdateState();
        }
        protected override bool IsInputKey(Keys k)
        {
            switch(k & Keys.KeyCode)
            {
                case Keys.Up: case Keys.Down: case Keys.PageUp: case Keys.PageDown:
                case Keys.Home: case Keys.End: case Keys.Enter: case Keys.Right: case Keys.Left: return true;
                default: return base.IsInputKey(k);
            }
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            int i=Model.SelectionIndex;
            lastMove=EnvironmentTick();
            if (e.KeyData==(Keys.Control|Keys.C)) { Copy(); e.SuppressKeyPress=true; return; }
            switch(e.KeyCode)
            {
                case Keys.Up: i=i<0 ? scroll.Value : i-1; break;
                case Keys.Down: i=i<0 ? scroll.Value : i+1; break;
                case Keys.Home: i=0; break;
                case Keys.End: i=Model.Items.Count-1; break;
                case Keys.PageUp: i=i<0 ? scroll.Value : i-VisibleRows; break;
                case Keys.PageDown: i=(i<0 ? scroll.Value : i)+VisibleRows; break;
                case Keys.Left: case Keys.Right:
                    if (i>=0 && Model.Selected.IsGroup && Model.Expanded.Contains(Model.Selected.Name)==(e.KeyCode==Keys.Left)) ToggleGroup();
                    else if (i>=0 && e.KeyCode==Keys.Left && Model.Grouped && Model.Expanded.Contains(Model.Selected.Name) && !Model.Selected.IsGroup)
                    {
                        while (i>0 && !Model.Items[i].IsGroup) i--;
                        SelectRow(i,true);
                    }
                    e.SuppressKeyPress=true; return;
                case Keys.Delete: e.SuppressKeyPress=true; End(); return;
                case Keys.Enter: e.SuppressKeyPress=true; Details(); return;
                case Keys.Apps: case Keys.F10:
                    if ((e.Shift || e.KeyCode==Keys.Apps) && i>=0)
                    {
                        RevealSelection();
                        MenuAt(new Point(Ui.D(38), head+(i-scroll.Value+1)*line));
                        e.SuppressKeyPress=true;
                    }
                    return;
                default: return;
            }
            SelectRow(Math.Max(0,Math.Min(i,Model.Items.Count-1)),true);
            e.SuppressKeyPress=true;
        }
    }
}
