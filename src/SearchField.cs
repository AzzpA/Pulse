using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LightTask
{
    internal sealed class SearchField : Panel
    {
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr h,int msg,IntPtr w,IntPtr l);
        [DllImport("user32.dll")] private static extern bool GetCaretPos(out Point point);

        // Keep a real edit control at the correct position for keyboard input,
        // scrolling, selection, IME and accessibility. Its GDI pixels must never
        // be composited directly onto the acrylic window, even while dragging.
        private sealed class Editor : TextBox
        {
            internal bool Composing;
            protected override void WndProc(ref Message m)
            {
                base.WndProc(ref m);
                var field=Parent as SearchField;
                if (field==null || IsDisposed) return;
                switch (m.Msg)
                {
                    case 0x10D: Composing=true; break; // WM_IME_STARTCOMPOSITION
                    case 0x10E: Composing=false; break;
                    case 0x10F: // WM_IME_COMPOSITION
                    case 0xB1:  // EM_SETSEL
                    case 0xB7:  // EM_SCROLLCARET
                    case 0x100: // WM_KEYDOWN
                    case 0x102: // WM_CHAR
                    case 0x201: case 0x202: case 0x203: // click, release, double-click
                        break;
                    case 0x200: case 0x113: // drag or selection auto-scroll
                        if (!Capture) return;
                        break;
                    default: return;
                }
                field.RefreshEditor();
            }
        }

        private readonly Editor editor;
        public TextBox Input { get { return editor; } }
        private readonly ActionButton clear;
        private readonly Timer blink=new Timer();
        private bool caret;
        private Bitmap textLayer;

        public SearchField()
        {
            SetStyle(Glass.PaintStyle,true);
            BackColor=Ui.Sheet;
            editor=new Editor {
                Font=Ui.Small, BorderStyle=BorderStyle.None, BackColor=Ui.Input, ForeColor=Ui.Ink,
                MaxLength=256, AccessibleName="搜索进程名、窗口标题或 PID", TabIndex=0,
                Region=new Region(Rectangle.Empty)
            };
            Glass.NativeWidget(editor,false);
            blink.Tick+=delegate { caret=!caret; Invalidate(editor.Bounds); };
            editor.GotFocus+=delegate { RefreshEditor(); Invalidate(); };
            editor.LostFocus+=delegate { RefreshEditor(); Invalidate(); };
            clear=new ActionButton("",Glyph.X) { AccessibleName="清空搜索", Visible=false, TabStop=false };
            clear.Click+=delegate { editor.Clear(); editor.Focus(); };
            editor.TextChanged+=delegate {
                clear.Visible=editor.TextLength>0;
                Arrange();
                RefreshEditor();
                Invalidate();
            };
            Controls.Add(editor);
            Controls.Add(clear);
            Cursor=Cursors.IBeam;
        }

        private void RefreshEditor()
        {
            if (IsDisposed || Disposing) return;
            caret=Visible && editor.Focused && editor.SelectionLength==0;
            int interval=SystemInformation.CaretBlinkTime;
            if (interval>0) blink.Interval=interval;
            blink.Enabled=caret && interval>0;
            Invalidate(editor.Bounds);
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (editor==null || IsDisposed || Disposing) return;
            RefreshEditor();
            if (!Visible) ReleaseLayer();
        }

        protected override void WndProc(ref Message m)
        {
            // An empty window region passes pointer hits to this panel. Forward
            // edit gestures in native client coordinates, including drag capture.
            const int move=0x200,leftDown=0x201,rightDown=0x204,rightDouble=0x206;
            if (editor!=null && ((m.Msg>=leftDown && m.Msg<=rightDouble) || (m.Msg==move && editor.Capture)))
            {
                long xy=m.LParam.ToInt64();
                var p=new Point(unchecked((short)xy),unchecked((short)(xy>>16)));
                if (editor.Bounds.Contains(p) || editor.Capture)
                {
                    int x=p.X-editor.Left,y=p.Y-editor.Top;
                    IntPtr pos=(IntPtr)((x&0xffff)|(y<<16));
                    if (m.Msg==leftDown || m.Msg==rightDown) editor.Focus();
                    m.Result=SendMessage(editor.Handle,m.Msg,m.WParam,pos);
                    return;
                }
            }
            base.WndProc(ref m);
        }

        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); editor.Focus(); }
        protected override void OnResize(EventArgs e) { base.OnResize(e); Arrange(); }
        private void Arrange()
        {
            if (editor==null || clear==null) return;
            int right=editor.TextLength==0 && Width>=Ui.D(252) ? 60 : 32;
            editor.SetBounds(Ui.D(34),(Height-editor.PreferredHeight)/2,Math.Max(0,Width-Ui.D(34+right)),editor.PreferredHeight);
            clear.SetBounds(Width-Ui.D(30),(Height-Ui.D(25))/2,Ui.D(25),Ui.D(25));
        }

        private void ReleaseLayer()
        {
            if (textLayer!=null) { textLayer.Dispose(); textLayer=null; }
        }

        private void PaintEditor(Graphics g)
        {
            var r=editor.Bounds;
            if (r.Width<=0 || r.Height<=0) return;
            if (editor.TextLength>0 || editor.Composing)
            {
                // EDIT does not preserve alpha. Print it into a small, reusable
                // RGB bitmap and copy it opaquely into the panel's glass pass.
                if (textLayer==null || textLayer.Size!=r.Size)
                {
                    ReleaseLayer();
                    textLayer=new Bitmap(r.Width,r.Height,PixelFormat.Format32bppRgb);
                }
                using (var layer=Graphics.FromImage(textLayer))
                {
                    layer.Clear(Ui.Input);
                    var dc=layer.GetHdc();
                    try { SendMessage(editor.Handle,0x318,dc,(IntPtr)12); } // WM_PRINTCLIENT with background
                    finally { layer.ReleaseHdc(dc); }
                }
                g.DrawImageUnscaled(textLayer,r.Location);
            }
            else if (!editor.Focused)
            {
                string hint=r.Width<Ui.D(158) ? "搜索进程或 PID" : "搜索名称、窗口或 PID";
                Ui.Text(g,hint,editor.Font,Ui.Blend(Ui.Input,Ui.Ink,66),r);
            }

            Point pos;
            if (caret && editor.Focused && editor.SelectionLength==0 && GetCaretPos(out pos))
            {
                int width=Math.Min(r.Width,Math.Max(1,SystemInformation.CaretWidth));
                int left=Math.Max(0,Math.Min(r.Width-width,pos.X));
                Ui.Box(g,Ui.Ink,r.Left+left,r.Top,width,r.Height);
            }
        }

        protected override void OnPaint(PaintEventArgs e) { Glass.Paint(this,e,RenderSearch); }
        private void RenderSearch(Graphics g,Rectangle clip)
        {
            Ui.Round(g,Rectangle.Inflate(ClientRectangle,-1,-1),Ui.D(11),Ui.Input,editor.Focused ? Ui.Accent : Ui.Blend(Ui.Input,Ui.Accent,34),editor.Focused ? Ui.D(2) : 1);
            Ui.DrawGlyph(g,Glyph.Glass,Ui.Faint,Ui.D(10),(Height-Ui.D(16))/2,Ui.D(16));
            if (clip.IntersectsWith(editor.Bounds)) PaintEditor(g);
            if (editor.TextLength==0 && Width>=Ui.D(252))
            {
                var key=new Rectangle(Width-Ui.D(54),(Height-Ui.D(22))/2,Ui.D(45),Ui.D(22));
                Ui.Round(g,key,Ui.D(6),Color.FromArgb(20,Ui.Muted),Ui.Line);
                Ui.Text(g,"Ctrl F",Ui.Tiny,Ui.Faint,key,TextFormatFlags.HorizontalCenter);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { blink.Dispose(); ReleaseLayer(); }
            base.Dispose(disposing);
        }
    }
}
