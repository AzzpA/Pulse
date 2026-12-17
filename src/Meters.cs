using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace LightTask
{
    internal sealed class Meters : Control
    {
        private static readonly string[] Labels = {"CPU","内存","I/O 读取","I/O 写入"};
        internal Action<Column> Rank;
        private int hot=-1;
        private static readonly Column[] Ranking={Column.Cpu,Column.Memory,Column.Read,Column.Write};
        private int active=-1,pressed=-1;
        private bool descending;
        internal int ActiveCard {get {return active;}}
        internal bool Descending {get {return descending;}}
        private Rectangle Card(int i)
        {
            int outer=Ui.D(12);
            int inner=Width-outer*2;
            return new Rectangle(outer+i*inner/4+Ui.D(4),Ui.D(10),
                (i+1)*inner/4-i*inner/4-Ui.D(8),Height-Ui.D(12));
        }
        private int Hit(Point point)
        {
            for (int i=0;i<Ranking.Length;i++) if (Card(i).Contains(point)) return i;
            return -1;
        }
        private void RefreshCard(int i)
        {
            if(i>=0 && Visible && IsHandleCreated) Invalidate(Card(i));
        }
        internal void MarkSort(Column sort,bool desc)
        {
            int i=Array.IndexOf(Ranking,sort);
            if (i==active && descending==desc) return;
            int old=active;
            active=i;
            descending=desc;
            AccessibleName=i<0 ? "资源使用情况" : Labels[i]+(desc ? "降序" : "升序");
            if (old!=active) RefreshCard(old);
            RefreshCard(active);
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button!=MouseButtons.Left) return;
            pressed=Hit(e.Location);
            RefreshCard(pressed);
        }
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture && pressed>=0)
            {
                int old=pressed;
                pressed=-1;
                RefreshCard(old);
            }
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int next=Hit(e.Location);
            if (next==hot) return;
            int old=hot;
            hot=next;
            Cursor=hot>=0 ? Cursors.Hand : Cursors.Default;
            RefreshCard(old);
            RefreshCard(hot);
        }
        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            int old=hot;
            hot=-1;
            RefreshCard(old);
        }
        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            int i=Hit(e.Location);
            if (e.Button==MouseButtons.Left && i>=0 && (pressed<0 || pressed==i) && Rank!=null)
                Rank(Ranking[i]);
        }
        private static readonly Glyph[] Symbols = {Glyph.Chip,Glyph.Ram,Glyph.Down,Glyph.Up};
        private const int Limit = 48;
        private readonly double[,] history = new double[4,Limit];
        private int count;
        private Sample latest;

        public Meters()
        {
            SetStyle(Glass.PaintStyle,true);
            BackColor = Ui.Surface;
            AccessibleName = "资源使用情况";
            AccessibleRole = AccessibleRole.Grouping;
            SetStyle(ControlStyles.StandardClick,true);
            SetStyle(ControlStyles.StandardDoubleClick,false);
            SetStyle(ControlStyles.Selectable,false);
            TabStop=false;
        }
        internal void Prepare() { if (!IsHandleCreated) CreateHandle(); }
        internal void ClearSnapshot() { latest=null; count=0; }
        public void Push(Sample s, bool reset)
        {
            latest = s;
            if (reset) count = 0;
            if (count >= Limit)
            {
                for (int i = 0; i < 4; i++)
                    for (int j = 1; j < count; j++) history[i,j-1] = history[i,j];
                count--;
            }
            history[0,count] = s.Cpu;
            history[1,count] = s.Memory;
            history[2,count] = s.Read;
            history[3,count] = s.Write;
            count++;
            AccessibleDescription = "CPU " + Format.Percent(s.Cpu) + "，内存 " + Format.Percent(s.Memory)
                + "，I/O 读取 " + Format.Rate(s.Read) + "，写入 " + Format.Rate(s.Write);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Glass.Paint(this,e,DrawMeters);
        }
        private void DrawMeters(Graphics g,Rectangle clip)
        {
            for (int i=0; i<4; i++)
            {
                Rectangle card=Card(i);
                if (!clip.IntersectsWith(card)) continue;
                bool selected=active==i;
                int pad=Ui.D(card.Width>=Ui.D(237)?16:10);
                int x=card.X+pad, w=card.Width-2*pad;
                Color hue=i==0 ? Ui.Blue : i==1 ? Ui.Purple : i==2 ? Ui.Green : Ui.Amber;
                int tint=pressed==i && hot==i ? 68 : selected ? 37 : hot==i ? 29 : 16;
                Ui.Round(g,card,Ui.D(17),Color.FromArgb(Ui.Theme.Light?145:51,Ui.Sheet),Color.Empty);
                Ui.Round(g,card,Ui.D(17),Color.FromArgb(tint,hue),selected||hot==i?hue:Ui.Edge,selected?Ui.D(1.25):1);
                int titleRight=x+w;
                if (selected)
                {
                    var badge=new Rectangle(titleRight-Ui.D(55),Ui.D(17),Ui.D(55),Ui.D(23));
                    Ui.Round(g,badge,Ui.D(8),Color.FromArgb(32,hue),Color.Empty);
                    Ui.DrawGlyph(g,descending ? Glyph.SortDown : Glyph.SortUp,hue,badge.X+Ui.D(5),badge.Y+Ui.D(4),Ui.D(15));
                    Ui.Text(g,descending?"降序":"升序",Ui.Small,hue,
                        new Rectangle(badge.X+Ui.D(21),badge.Y,Ui.D(34),badge.Height));
                    titleRight=badge.X-Ui.D(6);
                }
                Ui.DrawGlyph(g,Symbols[i],hue,x,Ui.D(21),Ui.D(17));
                int title = x+Ui.D(25);
                Ui.Text(g, Labels[i], Ui.Body, Ui.Muted, new Rectangle(title,Ui.D(16),w-Ui.D(25),Ui.D(26)));
                if ((i==1 || i==0) && latest != null)
                {
                    string hint = i==0 ? Environment.ProcessorCount+" 个逻辑处理器" :
                        Format.N((latest.TotalMemory-latest.FreeMemory)/1073741824d, "F1") + " / " +
                        Format.N(latest.TotalMemory/1073741824d, "F1") + " GB";
                    int hintX = title + Ui.Width(g,Labels[i],Ui.Body) + Ui.D(12);
                    if (hintX + Ui.Width(g,hint,Ui.Small) <= titleRight)
                        Ui.Text(g,hint,Ui.Small,Ui.Faint,new Rectangle(hintX,Ui.D(17),w-(hintX-x)+2,Ui.D(24)));
                }

                double v=count==0 ? -1 : history[i,count-1];
                string[] parts= i<2 ? new [] { v<0 ? "—" : Format.N(v,"F1"), v<0 ? "" : "%" } : Format.Rate(v).Split(' ');
                int width = Ui.Width(g,parts[0],Ui.Value);
                Ui.Text(g,parts[0],Ui.Value,Ui.Ink,new Rectangle(x,Ui.D(39),w,Ui.D(43)));
                if (parts.Length > 1 && parts[1].Length > 0)
                {
                    int padUnit = Ui.D(i<2 ? 3 : 5);
                    Ui.Text(g,parts[1],Ui.Unit,Ui.Muted,new Rectangle(x+width+padUnit,Ui.D(48),w-width-padUnit,Ui.D(37)));
                    width+=padUnit+Ui.Width(g,parts[1],Ui.Unit);
                }
                int graphX = Math.Max(x+width+Ui.D(12),x+Ui.D(i<2 ? 97 : 118));
                int graphW = x+w-graphX-Ui.D(3);
                if (graphW>=Ui.D(40) && count!=0) DrawGraph(g,i,new Rectangle(graphX,Ui.D(42),graphW,Ui.D(35)),hue);
            }
            // Leave the lower gutter clear for the tab row.
        }

        private void DrawGraph(Graphics g, int k, Rectangle area, Color color)
        {
            int first=0;
            while (first<count && history[k,first]<0) first++;
            int n=count-first;
            if (n<=0) return;
            double peak = k<2 ? 100 : 1024;
            for(int i=first;i<count;i++) peak = Math.Max(peak,history[k,i]);
            PointF[] pts = new PointF[n+2];
            for(int i=0;i<n;i++)
            {
                float x=area.Right - area.Width*(n-1-i)/(float)Math.Max(1,n-1);
                pts[i]=new PointF(x,area.Bottom-(float)(Math.Max(0,history[k,i+first])/peak*area.Height));
            }
            var mode = g.SmoothingMode;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            if (n>1)
            {
                pts[n] = new PointF(area.Right,area.Bottom);
                pts[n+1] = new PointF(area.Left,area.Bottom);
                using (var gradient=new LinearGradientBrush(area,Color.FromArgb(60,color),Color.FromArgb(7,color),90f))
                    g.FillPolygon(gradient,pts);
                using (var p = new Pen(color,1.7f*Ui.Scale){LineJoin=LineJoin.Round})
                {
                    Array.Resize(ref pts,n);
                    g.DrawLines(p,pts);
                }
            }
            var end = pts[n-1];
            float radius=2.6f*Ui.Scale;
            using (var b = new SolidBrush(color)) g.FillEllipse(b,end.X-radius,end.Y-radius,radius*2,radius*2);
            g.SmoothingMode=mode;
        }
    }
}
