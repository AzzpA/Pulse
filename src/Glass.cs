using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LightTask
{
    // WinForms' normal GDI back buffer discards alpha. Supply a premultiplied
    // DIB to the compositor and reuse the same short strip for all paint events.
    internal static class Glass
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Margins { public int Left,Right,Top,Bottom; }
        [StructLayout(LayoutKind.Sequential)]
        private struct BitmapHeader
        {
            public int Size,Width,Height;
            public ushort Planes,Bits;
            public int Compression,Bytes,X,Y,Used,Important;
        }
        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr w,int attr,ref int value,int bytes);
        [DllImport("dwmapi.dll")] private static extern int DwmExtendFrameIntoClientArea(IntPtr w,ref Margins margins);
        [DllImport("dwmapi.dll")] private static extern int DwmIsCompositionEnabled(out bool enabled);
        [DllImport("user32.dll",EntryPoint="GetWindowLongW")] private static extern int GetStyle(IntPtr w,int id);
        [DllImport("user32.dll",EntryPoint="SetWindowLongW")] private static extern int SetStyle(IntPtr w,int id,int value);
        [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr w,int key,byte alpha,int flags);
        [DllImport("uxtheme.dll",CharSet=CharSet.Unicode)] private static extern int SetWindowTheme(IntPtr w,string app,string parts);
        [DllImport("gdi32.dll")] private static extern int SetDIBitsToDevice(IntPtr dc,int x,int y,int w,int h,int x0,int y0,
            int start,int lines,IntPtr data,ref BitmapHeader header,int colorUse);

        public const ControlStyles PaintStyle = ControlStyles.Opaque|ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.ResizeRedraw;
        private const int Strip=128;
        private static int capacity;
        private static Bitmap shared;
        private static IntPtr memory;
        private static Graphics paint;
        internal static bool Native { get; private set; }
        internal static int BufferBytes { get { return capacity*Strip*4; } }

        public static void ThemeFrame(IntPtr window)
        {
            int on=Ui.Theme.Light?0:1, round=2;
            DwmSetWindowAttribute(window,20,ref on,4);
            DwmSetWindowAttribute(window,33,ref round,4);
            int border=ColorTranslator.ToWin32(Ui.Blend(Ui.Sheet,Ui.Accent,32));
            DwmSetWindowAttribute(window,34,ref border,4);
        }

        public static void Enable(IntPtr window)
        {
            Native=false;
            bool composing;
            if (DwmIsCompositionEnabled(out composing)!=0 || !composing) return;
            ThemeFrame(window);
            int kind=Ui.Acrylic && !SystemInformation.HighContrast ? 3 : 1;
            var margins=new Margins();
            if (kind==1) DwmExtendFrameIntoClientArea(window,ref margins);
            if (DwmSetWindowAttribute(window,38,ref kind,4)!=0 || kind==1) return;
            margins=new Margins {Left=-1,Right=-1,Top=-1,Bottom=-1};
            Native=DwmExtendFrameIntoClientArea(window,ref margins)==0;
        }

        // Native GDI edit and scrollbar widgets must paint at full opacity.
        public static void NativeWidget(Control c,bool overGlass=true)
        {
            c.HandleCreated+=delegate { StyleWidget(c,overGlass); };
        }
        public static void StyleWidget(Control c,bool overGlass)
        {
            if (!c.IsHandleCreated) return;
            IntPtr h=c.Handle;
            SetWindowTheme(h,Ui.Theme.Light?"Explorer":"DarkMode_Explorer",null);
            if (!overGlass) return;
            int style=GetStyle(h,-20);
            if (Native)
            {
                SetStyle(h,-20,style|0x80000);
                if (!SetLayeredWindowAttributes(h,0,255,2)) SetStyle(h,-20,style);
            }
            else if ((style & 0x80000)!=0) SetStyle(h,-20,style & ~0x80000);
        }
        private static void Reserve(int width)
        {
            if (width<=capacity) return;
            Release();
            capacity=(width+255)&~255;
            memory=Marshal.AllocHGlobal(checked(capacity*Strip*4));
            shared=new Bitmap(capacity,Strip,capacity*4,PixelFormat.Format32bppPArgb,memory);
            paint=Graphics.FromImage(shared);
            paint.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
        }
        public static void Release()
        {
            if (paint!=null) {paint.Dispose();paint=null;}
            if (shared!=null) {shared.Dispose();shared=null;}
            if (memory!=IntPtr.Zero) {Marshal.FreeHGlobal(memory);memory=IntPtr.Zero;}
            capacity=0;
        }
        private static void Ground(Graphics g,Control control,Rectangle clip)
        {
            int dx=0,dy=0;
            Control root=control;
            while (root.Parent!=null)
            {
                dx+=root.Left;
                dy+=root.Top;
                root=root.Parent;
            }
            if (!(root is MainWindow)) { g.Clear(Ui.Sheet); return; }
            var palette=Ui.Theme;
            int alpha=Native?(palette.Light?186:137):255;
            var area=new Rectangle(-dx,-dy,Math.Max(1,root.ClientSize.Width),Math.Max(1,root.ClientSize.Height));
            using (var b=new LinearGradientBrush(area,palette.Start,palette.End,30f))
            {
                b.InterpolationColors=new ColorBlend {
                    Colors=new [] {Color.FromArgb(alpha,palette.Start),Color.FromArgb(alpha,palette.Base),Color.FromArgb(alpha,palette.End)},
                    Positions=new [] {0f,0.54f,1f}
                };
                g.CompositingMode=CompositingMode.SourceCopy;
                g.FillRectangle(b,clip);
                g.CompositingMode=CompositingMode.SourceOver;
            }
        }

        public static void Paint(Control control,PaintEventArgs e,Action<Graphics,Rectangle> draw)
        {
            Paint(control,e,draw,control.ClientRectangle);
        }

        internal static void Paint(Control control,PaintEventArgs e,Action<Graphics,Rectangle> draw,Rectangle area)
        {
            Rectangle clip=Rectangle.Intersect(area,e.ClipRectangle);
            if (clip.Width<1 || clip.Height<1) return;
            Reserve(clip.Width);
            IntPtr dc=e.Graphics.GetHdc();
            try
            {
                var info=new BitmapHeader { Size=40,Width=capacity,Planes=1,Bits=32 };
                for(int y=clip.Top;y<clip.Bottom;y+=Strip)
                {
                    var region=new Rectangle(clip.X,y,clip.Width,Math.Min(Strip,clip.Bottom-y));
                    GraphicsState state=paint.Save();
                    try
                    {
                        paint.TranslateTransform(-clip.X,-y);
                        paint.SetClip(region);
                        Ground(paint,control,region);
                        draw(paint,region);
                        paint.Flush(FlushIntention.Sync);
                        info.Height=-region.Height;
                        SetDIBitsToDevice(dc,region.X,region.Y,region.Width,region.Height,0,0,0,region.Height,memory,ref info,0);
                    }
                    finally {paint.Restore(state);}
                }
            }
            finally {e.Graphics.ReleaseHdc(dc);}
        }
    }
}
