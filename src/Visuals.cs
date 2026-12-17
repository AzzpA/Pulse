using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace LightTask
{
    internal enum Glyph { None, Chip, Ram, Down, Up, Glass, X, Stop, Pin, Pause, Play, Refresh, Chevron, App, Arrow, SortDown, SortUp, Palette, Layers, Check, Right, Compact, Minimize, Maximize, Restore, Close }

    internal static partial class Ui
    {
        public static readonly float Scale;
        public static readonly Font Body, Small, Strong, Numeral, Value, Unit, Tiny, Emphasis;
        private static readonly StringFormat Left = Align(StringAlignment.Near);
        private static readonly StringFormat Right = Align(StringAlignment.Far);
        private static readonly StringFormat Center = Align(StringAlignment.Center);
        private static StringFormat Align(StringAlignment alignment)
        {
            var f=(StringFormat)StringFormat.GenericTypographic.Clone();
            f.FormatFlags=StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.FitBlackBox;
            f.Alignment=alignment; f.LineAlignment=StringAlignment.Center;
            f.Trimming=StringTrimming.EllipsisCharacter;
            return f;
        }
        static Ui()
        {
            LoadTheme();
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) Scale = g.DpiX / 96f;
            Body = FontAt("Microsoft YaHei UI", 14, false);
            Small = FontAt("Microsoft YaHei UI", 13, false);
            Strong = FontAt("Microsoft YaHei UI", 14, true);
            Numeral = FontAt("Segoe UI", 14.5f, false);
            Emphasis = FontAt("Segoe UI Semibold", 14.5f, false);
            Value = FontAt("Segoe UI Semibold", 29, false);
            Unit = FontAt("Segoe UI Semibold", 16, false);
            Tiny = FontAt("Segoe UI", 12.5f, false);
        }
        private static Font FontAt(string family, float n, bool bold)
        {
            return new Font(family, Scale * n, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        }
        public static int D(double n) { return (int)Math.Round(n * Scale, MidpointRounding.AwayFromZero); }
        public static Color Hex(int value) { return Color.FromArgb(unchecked((int)0xFF000000) | value); }
        public static int Width(Graphics g, string text, Font f)
        {
            return string.IsNullOrEmpty(text) ? 0 : (int)Math.Ceiling(g.MeasureString(text,f,32767,Left).Width);
        }
        public static void Text(Graphics g, string text, Font f, Color c, Rectangle r, TextFormatFlags align=TextFormatFlags.Left)
        {
            if (string.IsNullOrEmpty(text) || r.Width < 1 || r.Height < 1) return;
            var format = align==TextFormatFlags.Right ? Right : align==TextFormatFlags.HorizontalCenter ? Center : Left;
            using(var brush=new SolidBrush(c)) g.DrawString(text,f,brush,r,format);
        }
        public static void Box(Graphics g, Color c, int x, int y, int w, int h)
        {
            if (w <= 0 || h <= 0) return;
            using (var brush = new SolidBrush(c)) g.FillRectangle(brush,x,y,w,h);
        }
        public static void Round(Graphics g, Rectangle r, int radius, Color fill, Color border, int thickness = 1)
        {
            int d = Math.Min(Math.Min(r.Width-1,r.Height-1),Math.Max(1,radius*2));
            if (d <= 0) return;
            int x=r.Left,y=r.Top, xr=r.Right-1-d, yb=r.Bottom-1-d;
            var mode = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var shape = new GraphicsPath())
            {
                shape.AddArc(x,y,d,d,180,90);
                shape.AddArc(xr,y,d,d,270,90);
                shape.AddArc(xr,yb,d,d,0,90);
                shape.AddArc(x,yb,d,d,90,90);
                shape.CloseFigure();
                if (!fill.IsEmpty) using (var b = new SolidBrush(fill)) g.FillPath(b,shape);
                if (!border.IsEmpty) using (var p = new Pen(border,thickness)) g.DrawPath(p,shape);
            }
            g.SmoothingMode = mode;
        }

        public static void DrawGlyph(Graphics g, Glyph type, Color color, int x, int y, int side)
        {
            if (type == Glyph.None) return;
            GraphicsState saved = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(x,y);
            g.ScaleTransform(side/20f,side/20f);
            using (var p = new Pen(color,1.7f) { LineJoin=LineJoin.Round, StartCap=LineCap.Round, EndCap=LineCap.Round })
            using (var b = new SolidBrush(color))
            {
                switch (type)
                {
                    case Glyph.Chip:
                        g.DrawRectangle(p,4,4,12,12); g.DrawRectangle(p,8,8,4,4);
                        for(int i=7;i<=13;i+=6)
                        {
                            g.DrawLine(p,i,1,i,4); g.DrawLine(p,i,16,i,19);
                            g.DrawLine(p,1,i,4,i); g.DrawLine(p,16,i,19,i);
                        }
                        break;
                    case Glyph.Ram:
                        g.DrawRectangle(p,1.5f,4,17,10);
                        for(int i=4;i<18;i+=4) { g.DrawLine(p,i,14,i,16.5f); g.DrawLine(p,i,8,i,10); }
                        break;
                    case Glyph.Down: case Glyph.Up:
                        g.DrawLine(p,10,2,10,13);
                        if (type==Glyph.Down) { g.DrawLine(p,5,8,10,13); g.DrawLine(p,15,8,10,13); }
                        else { g.DrawLine(p,5,7,10,2); g.DrawLine(p,15,7,10,2); }
                        g.DrawLines(p,new [] {new Point(2,13),new Point(2,17),new Point(18,17),new Point(18,13)});
                        break;
                    case Glyph.Palette:
                        g.DrawBezier(p,10,1.5f,0,1.5f,-2,16,8,18);
                        g.DrawBezier(p,8,18,14,19,8,12,13,12);
                        g.DrawBezier(p,13,12,22,12,19,1.5f,10,1.5f);
                        g.FillEllipse(b,4,8,2.5f,2.5f); g.FillEllipse(b,7.2f,5,2.5f,2.5f); g.FillEllipse(b,12,5.5f,2.5f,2.5f);
                        break;
                    case Glyph.Layers:
                        g.DrawPolygon(p,new []{new Point(2,7),new Point(10,3),new Point(18,7),new Point(10,11)});
                        g.DrawLines(p,new []{new Point(2,11),new Point(10,15),new Point(18,11)});
                        g.DrawLines(p,new []{new Point(2,14),new Point(10,18),new Point(18,14)});
                        break;
                    case Glyph.Check: g.DrawLine(p,3,10,8,15);g.DrawLine(p,8,15,17,5);break;
                    case Glyph.Right: g.DrawLine(p,7,4,13,10);g.DrawLine(p,13,10,7,16);break;
                    case Glyph.Glass: g.DrawEllipse(p,2,2,11.7f,11.7f); g.DrawLine(p,12.5f,12.5f,18,18); break;
                    case Glyph.X: g.DrawLine(p,5,5,15,15); g.DrawLine(p,15,5,5,15); break;
                    case Glyph.Stop: g.DrawEllipse(p,2,2,16,16); g.FillRectangle(b,7,7,6,6); break;
                    case Glyph.Pin:
                        g.TranslateTransform(10,10); g.RotateTransform(38); g.TranslateTransform(-10,-10);
                        g.DrawLine(p,5,2,15,2);
                        g.DrawLines(p,new [] {new Point(6,2),new Point(7,8),new Point(4,11),new Point(4,12),new Point(16,12),new Point(16,11),new Point(13,8),new Point(14,2)});
                        g.DrawLine(p,10,12,10,19);
                        break;
                    case Glyph.Compact:
                        g.DrawLine(p,3,5,17,5); g.DrawLine(p,3,10,17,10); g.DrawLine(p,3,15,17,15);
                        break;
                    case Glyph.Minimize: case Glyph.Maximize: case Glyph.Restore: case Glyph.Close:
                        p.Width=1.3f;
                        if (type==Glyph.Minimize) g.DrawLine(p,4,10,16,10);
                        if (type==Glyph.Maximize) g.DrawRectangle(p,4,4,12,12);
                        if (type==Glyph.Restore)
                        {
                            g.DrawRectangle(p,3,6,11,11);
                            g.DrawLines(p,new [] {new Point(6,6),new Point(6,3),new Point(17,3),new Point(17,14),new Point(14,14)});
                        }
                        if (type==Glyph.Close)
                        {
                            g.DrawLine(p,4,4,16,16);
                            g.DrawLine(p,4,16,16,4);
                        }
                        break;
                    case Glyph.Pause: p.Width=2.7f; g.DrawLine(p,6,4,6,16); g.DrawLine(p,14,4,14,16); break;
                    case Glyph.Play: g.FillPolygon(b,new [] {new Point(5,2),new Point(17,10),new Point(5,18)}); break;
                    case Glyph.Refresh: g.DrawArc(p,3,3,14,14,0,304); g.DrawLine(p,15,1,15,6); g.DrawLine(p,10,6,15,6); break;
                    case Glyph.Chevron: g.DrawLine(p,4,7,10,13); g.DrawLine(p,10,13,16,7); break;
                    case Glyph.App: g.DrawRectangle(p,2,3,16,14); g.DrawLine(p,2,7,18,7); break;
                    case Glyph.Arrow: g.DrawLine(p,3,17,16,4); g.DrawLine(p,6,4,16,4); g.DrawLine(p,16,4,16,14); break;
                    case Glyph.SortDown: case Glyph.SortUp:
                        if (type == Glyph.SortUp) {g.TranslateTransform(20,20);g.RotateTransform(180);}
                        p.Width = 2.1f;
                        g.DrawLine(p,10,2,10,17); g.DrawLine(p,4,11,10,17); g.DrawLine(p,16,11,10,17); break;
                }
            }
            g.Restore(saved);
        }
    }
}
