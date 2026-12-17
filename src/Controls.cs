using System;
using System.Drawing;
using System.Windows.Forms;

namespace LightTask
{
    internal sealed class ActionButton : Button
    {
        public Glyph Symbol;
        public bool Active, Danger, IsSwitch;
        internal bool CaptionHover;
        public string Count;
        private bool over, down, keyboard;
        internal MainWindow Surface;
        internal string Hint;

        // The main window paints commands in its own glass pass. Dialog and
        // search buttons still use the normal WinForms control path.
        public new void Invalidate()
        {
            if (Surface==null) base.Invalidate();
            else if (Visible) Surface.Invalidate(Bounds);
        }
        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            if (Surface!=null) Invalidate();
        }
        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            if (Surface!=null) Invalidate();
        }
        internal void DrawOn(Graphics g,bool hover,bool pressed,bool focus)
        {
            var state=g.Save();
            try
            {
                g.TranslateTransform(Left,Top);
                g.IntersectClip(ClientRectangle);
                over=hover;
                down=pressed;
                keyboard=focus;
                RenderButton(g,ClientRectangle);
            }
            finally { g.Restore(state); }
        }
        public ActionButton(string label, Glyph glyph)
        {
            Text = label;
            AccessibleName = label;
            Symbol = glyph;
            Font = Ui.Small;
            Cursor = Cursors.Hand;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            BackColor = Ui.Sheet;
            UseVisualStyleBackColor = false;
            DoubleBuffered=false;
            SetStyle(Glass.PaintStyle, true);
        }
        protected override void OnMouseEnter(EventArgs e) { over = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { down = over = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = e.Button == MouseButtons.Left; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            Glass.Paint(this,e,RenderButton);
        }
        private void RenderButton(Graphics g,Rectangle clip)
        {
            if (Parent is SearchField) Ui.Box(g,Ui.Input,0,0,Width,Height);
            Color fg = !Enabled ? Ui.Faint : Active ? Ui.Accent : Ui.Muted;
            bool hot = Enabled && (over || CaptionHover);
            if (IsSwitch)
            {
                if (hot || down)
                    Ui.Round(g,ClientRectangle,Ui.D(9),down ? Color.FromArgb(54,Ui.Accent) : Ui.Hover,Color.Empty);
                int w=Ui.D(30), h=Ui.D(17), gap=Ui.D(8);
                int left=(Width-Ui.Width(g,Text,Font)-gap-w)/2;
                int right=Width-left-w;
                Ui.Text(g,Text,Font,hot ? Ui.Ink : Ui.Muted,new Rectangle(left,0,right-left,Height));
                var track=new Rectangle(right,(Height-h)/2,w,h);
                Ui.Round(g,track,h/2,Active?Ui.Accent:Ui.Hover,Active?Color.Empty:Ui.Faint);
                int knob=Ui.D(11), inset=(h-knob)/2;
                var circle=new Rectangle(Active ? track.Right-inset-knob : track.Left+inset,track.Top+inset,knob,knob);
                Ui.Round(g,circle,knob/2,Active ? Ui.Surface : Ui.Muted,Color.Empty);
            }
            else if (Symbol==Glyph.Minimize || Symbol==Glyph.Maximize || Symbol==Glyph.Restore || Symbol==Glyph.Close)
            {
                if (down || hot)
                {
                    bool close=Symbol==Glyph.Close;
                    Ui.Box(g,close?Ui.Hex(down?0xB92334:0xD9293F):down?Ui.Edge:Ui.Hover,0,0,Width,Height);
                    fg=close ? Color.White : Ui.Ink;
                }
                int side=Ui.D(16);
                Ui.DrawGlyph(g,Symbol,fg,(Width-side)/2,(Height-side)/2,side);
            }
            else if (Count != null)
            {
                Font f = Active ? Ui.Strong : Ui.Body;
                if (hot) fg = Ui.Ink;
                int height=Ui.D(32);
                var tab=new Rectangle(Ui.D(3),(Height-height)/2,Width-Ui.D(6),height);
                if (Active || hot)
                    Ui.Round(g,tab,Ui.D(11),Active ? Color.FromArgb(down ? 77 : 39,Ui.Accent) : Ui.Hover,
                        Active ? Color.FromArgb(105,Ui.Accent) : Ui.Line);
                if (Active) fg=Ui.Blend(Ui.Accent,Ui.Ink,35);
                int w = Ui.Width(g,Text, f), num = Ui.Width(g,Count, Ui.Numeral);
                int gap = string.IsNullOrEmpty(Count) ? 0 : Ui.D(6);
                int x = (Width - w - num - gap) / 2;
                Ui.Text(g, Text, f, fg, new Rectangle(x,0,w+2,Height));
                Ui.Text(g, Count, Ui.Numeral, Active ? Ui.Accent : Ui.Faint, new Rectangle(x+w+gap,0,num+2,Height));
            }
            else
            {
                if (Danger)
                {
                    var fill = !Enabled ? Color.FromArgb(24,Ui.Ink) : down ? Ui.Hex(0xDE7B9C) : hot ? Ui.Hex(0xFFB7CA) : Ui.Hex(0xF89BB7);
                    if (Enabled) fg = Ui.Hex(0x2F0F20);
                    Ui.Round(g,ClientRectangle,Ui.D(11),fill,Ui.Edge);
                }
                else if (down || hot || Active)
                {
                    Ui.Round(g,ClientRectangle,Ui.D(10), down ? Color.FromArgb(72,Ui.Accent) : Active ? Color.FromArgb(48,Ui.Accent) : Ui.Hover,Ui.Edge);
                    fg = Active ? Ui.Blend(Ui.Accent,Ui.Ink,35) : Ui.Ink;
                }
                int side = Symbol == Glyph.None ? 0 : Ui.D(17);
                int tw = Text.Length > 0 ? Ui.Width(g,Text,Font) : 0;
                int gap = tw > 0 && side > 0 ? Ui.D(6) : 0;
                int x = (Width-tw-side-gap)/2;
                if (Symbol == Glyph.Chevron)
                {
                    Ui.Text(g,Text,Font,fg,new Rectangle(x,0,tw+2,Height));
                    x += tw + gap;
                }
                else if (tw > 0) Ui.Text(g,Text,Font,fg,new Rectangle(x+side+gap,0,tw+2,Height));
                Ui.DrawGlyph(g,Symbol,Symbol==Glyph.Chip ? Ui.Blue : Symbol==Glyph.Ram ? Ui.Purple : fg,x,(Height-side)/2,side);
            }
            if (keyboard || (Surface==null && Focused && ShowFocusCues)) Ui.Round(g,Rectangle.Inflate(ClientRectangle,-2,-2),Ui.D(9),Color.Empty,Danger ? Ui.Surface : Ui.Accent);
        }
    }
}
