using System;
using System.Drawing;
using System.Windows.Forms;
using Microsoft.Win32;

namespace LightTask
{
    // Read once per view. No UI assemblies or settings are needed by the tray host.
    internal static class Preferences
    {
        internal static string Key=@"Software\PulseTaskManager";
        internal static int Get(string name,int fallback)
        {
            try
            {
                using(var key=Registry.CurrentUser.OpenSubKey(Key))
                {
                    object v=key==null ? null : key.GetValue(name);
                    return v is int ? (int)v : fallback;
                }
            }
            catch (System.IO.IOException) {}
            catch (UnauthorizedAccessException) {}
            catch (System.Security.SecurityException) {}
            return fallback;
        }
        internal static bool Put(string name,int value)
        {
            try
            {
                using(var key=Registry.CurrentUser.CreateSubKey(Key))
                    key.SetValue(name,value,RegistryValueKind.DWord);
                return true;
            }
            catch (System.IO.IOException) {}
            catch (UnauthorizedAccessException) {}
            catch (System.Security.SecurityException) {}
            return false;
        }
    }

    internal sealed class Palette
    {
        internal readonly string Title;
        internal readonly Color Start,Base,End,Sheet,Input,Accent,Ink;
        internal readonly bool Light;
        internal Palette(string title,int start,int mid,int end,int sheet,int edit,int accent,int ink,bool light=false)
        {
            Title=title; Start=Ui.Hex(start); Base=Ui.Hex(mid); End=Ui.Hex(end);
            Sheet=Ui.Hex(sheet); Input=Ui.Hex(edit); Accent=Ui.Hex(accent); Ink=Ui.Hex(ink); Light=light;
        }
    }

    internal static partial class Ui
    {
        internal static readonly Palette[] Palettes = {
            new Palette("玫瑰雾",0x3F2032,0x1D131A,0x291D2F,0x2E2229,0x392A34,0xF4ACCD,0xFFF3F8),
            new Palette("薄荷夜",0x12383D,0x0C1A23,0x0C2333,0x132B32,0x1A343E,0x73F1CE,0xF1FFFC),
            new Palette("深海蓝",0x17365B,0x0D192D,0x1D2346,0x17253F,0x203250,0x86C9FF,0xF2F8FF),
            new Palette("暮光紫",0x39235B,0x1D1533,0x211C41,0x2C2342,0x382C53,0xC6ABFF,0xFBF5FF),
            new Palette("石墨黑",0x27282E,0x101113,0x191B20,0x202226,0x2B2D33,0xC1D2EB,0xF6F8FC),
            new Palette("云朵白",0xF4FAFF,0xEDF2FC,0xF8F4FF,0xF9FBFF,0xFFFFFF,0x245EC2,0x152639,true)
        };
        internal static int ThemeIndex {get; private set;}
        internal static Palette Theme {get {return Palettes[ThemeIndex];}}
        internal static bool Acrylic {get; private set;}
        internal static Color Ink,Muted,Faint,Line,Hover,Accent,Surface,Sheet,Input,Green,Purple,Amber,Red,Blue,Edge;
        internal static Color Blend(Color a,Color b,int percent)
        {
            int x=100-percent;
            return Color.FromArgb((a.R*x+b.R*percent)/100,(a.G*x+b.G*percent)/100,(a.B*x+b.B*percent)/100);
        }
        internal static void LoadTheme()
        {
            ApplyColors(Preferences.Get("Theme",0),Preferences.Get("Acrylic",1)!=0);
        }
        internal static void ApplyColors(int index,bool acrylic)
        {
            ThemeIndex=index>=0 && index<Palettes.Length ? index : 0;
            Acrylic=acrylic;
            Palette p=Theme;
            Ink=p.Ink; Surface=p.Base; Sheet=p.Sheet; Input=p.Input; Accent=p.Accent;
            Muted=Blend(Ink,Sheet,10); Faint=Blend(Ink,Sheet,p.Light?25:22);
            Line=Color.FromArgb(42,Ink); Edge=Color.FromArgb(55,Ink); Hover=Color.FromArgb(p.Light?18:24,Ink);
            Green=Hex(p.Light?0x006954:0x8BE7CB); Purple=Hex(p.Light?0x7043A9:0xDDBBFF);
            Amber=Hex(p.Light?0x995000:0xFFCD8F); Red=Hex(p.Light?0xB51D42:0xFFA0B2);
            Blue=Hex(p.Light?0x1D5BB4:0xAFCEFF);
        }
    }

    internal sealed partial class MainWindow
    {
        internal readonly ActionButton theme=new ActionButton("主题",Glyph.Palette) { TabIndex=14, AccessibleName="选择颜色主题和毛玻璃" };

        private void Remember(string key,int value)
        {
            if (!Preferences.Put(key,value)) ShowNotice("设置已生效，下次打开时需重新选择");
        }
        internal void ApplyTheme(int index,bool glass)
        {
            Ui.ApplyColors(index,glass);
            BackColor=Ui.Surface;
            Glass.Enable(Handle);
            grid.SetTheme();
            meters.BackColor=Ui.Surface;
            search.BackColor=Ui.Sheet;
            search.Input.BackColor=Ui.Input;
            search.Input.ForeColor=Ui.Ink;
            Glass.StyleWidget(search.Input,false);
            Remember("Theme",Ui.ThemeIndex);
            Remember("Acrylic",glass ? 1 : 0);
            SetHint(theme,"主题 · "+Ui.Theme.Title+"  (Ctrl + Shift + T)");
            Invalidate(true);
        }

        // Standard menu keyboard handling with a real color sample for each theme.
        private sealed class Swatch : ToolStripMenuItem
        {
            private readonly int index;
            public Swatch(int i) : base(i<0 ? "毛玻璃" : Ui.Palettes[i].Title)
            {
                index=i;
                AutoSize=false;
                Size=new Size(Ui.D(188),Ui.D(35));
                Checked=i<0 ? Ui.Acrylic : i==Ui.ThemeIndex;
                AccessibleName=Text+(Checked ? "，已选中" : "");
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g=e.Graphics;
                g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                if (Selected || (Checked && index>=0))
                    Ui.Round(g,new Rectangle(1,1,Width-2,Height-2),Ui.D(8),Color.FromArgb(Selected?57:36,Ui.Accent),Color.Empty);
                if (index>=0)
                {
                    var p=Ui.Palettes[index];
                    int d=Ui.D(21);
                    Ui.Round(g,new Rectangle(Ui.D(10),(Height-d)/2,d,d),Ui.D(7),p.Start,Ui.Edge);
                    int dot=Ui.D(10);
                    Ui.Round(g,new Rectangle(Ui.D(10)+(d-dot)/2,(Height-dot)/2,dot,dot),dot/2,p.Accent,Color.Empty);
                    if (Checked) Ui.DrawGlyph(g,Glyph.Check,Ui.Accent,Width-Ui.D(27),(Height-Ui.D(16))/2,Ui.D(16));
                }
                else
                {
                    Ui.DrawGlyph(g,Glyph.Layers,Ui.Accent,Ui.D(12),(Height-Ui.D(17))/2,Ui.D(17));
                    var r=new Rectangle(Width-Ui.D(46),(Height-Ui.D(18))/2,Ui.D(34),Ui.D(18));
                    Ui.Round(g,r,Ui.D(9),Checked ? Ui.Accent : Ui.Blend(Ui.Sheet,Ui.Ink,25),Color.Empty);
                    int d=Ui.D(12),gap=(r.Height-d)/2;
                    Ui.Round(g,new Rectangle(Checked?r.Right-d-gap:r.Left+gap,r.Y+gap,d,d),d/2,Ui.Sheet,Color.Empty);
                }
                Ui.Text(g,Text,Ui.Body,Checked && index>=0 ? Ui.Accent : Ui.Ink,
                    new Rectangle(Ui.D(42),0,Width-Ui.D(92),Height));
            }
        }
        internal ContextMenuStrip ThemeOptions()
        {
            var menu=NewMenu();
            menu.ShowImageMargin=false;
            menu.Padding=new Padding(Ui.D(5));
            menu.MinimumSize=new Size(Ui.D(198),0);
            for (int i=0;i<Ui.Palettes.Length;i++)
            {
                int index=i;
                var item=new Swatch(index);
                item.Click+=delegate { ApplyTheme(index,Ui.Acrylic); };
                menu.Items.Add(item);
            }
            menu.Items.Add(new ToolStripSeparator());
            var glass=new Swatch(-1);
            glass.Click+=delegate { ApplyTheme(Ui.ThemeIndex,!Ui.Acrylic); };
            menu.Items.Add(glass);
            return menu;
        }
        private void ShowThemes()
        {
            var menu=ThemeOptions();
            if (PanelMode) menu.Show(this,new Point(theme.Right,theme.Bottom),ToolStripDropDownDirection.BelowLeft);
            else menu.Show(this,new Point(theme.Left,theme.Bottom),ToolStripDropDownDirection.BelowRight);
        }
    }
}
