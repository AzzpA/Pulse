using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace LightTask
{
    internal sealed partial class MainWindow
    {
        private sealed class MenuColors : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground { get { return Ui.Sheet; } }
            public override Color ImageMarginGradientBegin { get { return Ui.Sheet; } }
            public override Color ImageMarginGradientMiddle { get { return Ui.Sheet; } }
            public override Color ImageMarginGradientEnd { get { return Ui.Sheet; } }
            public override Color MenuBorder { get { return Ui.Blend(Ui.Sheet,Ui.Ink,28); } }
            public override Color MenuItemBorder { get { return Ui.Blend(Ui.Sheet,Ui.Accent,54); } }
            public override Color MenuItemSelected { get { return Ui.Blend(Ui.Sheet,Ui.Accent,24); } }
            public override Color CheckBackground { get { return Ui.Accent; } }
            public override Color CheckSelectedBackground { get { return Ui.Accent; } }
            public override Color SeparatorDark { get { return Ui.Blend(Ui.Sheet,Ui.Ink,16); } }
            public override Color SeparatorLight { get { return Ui.Sheet; } }
        }
        private ContextMenuStrip NewMenu()
        {
            var menu = new ContextMenuStrip { Font=Ui.Body, ForeColor=Ui.Ink, BackColor=Ui.Sheet,
                Renderer=new ToolStripProfessionalRenderer(new MenuColors()) { RoundedEdges=false } };
            // ToolStrip still needs the HWND while it dispatches the item click.
            menu.Closed+=delegate {
                if (!IsDisposed && IsHandleCreated) BeginInvoke((Action)menu.Dispose);
                else menu.Dispose();
            };
            return menu;
        }
        private void RateMenu()
        {
            var menu = NewMenu();
            foreach (int period in Intervals)
            {
                int ms = period;
                string label = Format.N(ms/1000d,"0.#")+" 秒";
                var entry = new ToolStripMenuItem(label) { Checked=cadence==ms };
                entry.Click += delegate { SetInterval(ms); Remember("Interval",ms); };
                menu.Items.Add(entry);
            }
            if (PanelMode) menu.Show(this,speed.Location,ToolStripDropDownDirection.AboveRight);
            else menu.Show(this,new Point(speed.Right,speed.Bottom),ToolStripDropDownDirection.BelowLeft);
        }
        private void ShowMenu(Point location)
        {
            var r=grid.Model.Selected;
            if (r==null) return;
            var menu=NewMenu();
            menu.ShowImageMargin=false;
            if (r.IsGroup)
            {
                menu.Items.Add(grid.Model.Expanded.Contains(r.Name) ? "收起进程" : "展开进程",null,delegate {
                    if (r.SameAs(grid.Model.Selected)) grid.ToggleGroup();
                });
                menu.Items.Add("复制汇总信息",null,delegate { CopyInfo(r); });
                menu.Show(grid,location);
                return;
            }
            menu.Items.Add(new ToolStripMenuItem("进程详情",null,delegate { Details(r); }) { ShortcutKeyDisplayString="Enter" });
            menu.Items.Add(new ToolStripMenuItem("切换到窗口",null,delegate { SwitchWindow(r); }) { Enabled=r.HasWindow });
            menu.Items.Add(new ToolStripMenuItem("打开文件所在位置",null,delegate { Locate(r); }));
            menu.Items.Add(new ToolStripMenuItem("复制进程信息",null,delegate { CopyInfo(r); }) { ShortcutKeyDisplayString="Ctrl+C" });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("结束任务…",null,delegate { EndConfirmed(r); }) {
                ShortcutKeyDisplayString="Delete", ForeColor=Ui.Red, Enabled=ProcessOps.Restriction(r)==null });
            menu.Show(grid,location);
        }
        private void CopyInfo(TaskRow r)
        {
            if (r==null) return;
            try { Clipboard.SetText(Format.Info(r)); ShowNotice("已复制 "+r.Name+" 的信息"); }
            catch (Exception ex) { ShowProblem("无法复制",ex); }
        }
        private void SwitchWindow(TaskRow r)
        {
            try { ProcessOps.Switch(r); }
            catch (Exception ex) { ShowProblem("无法切换窗口",ex); }
        }
        private void Locate(TaskRow r)
        {
            try
            {
                string path=ProcessOps.PathOf(r);
                if (path.IndexOf('"')>=0 || path.Length<3 || path[1]!=':') throw new InvalidOperationException("仅能定位本地程序文件。");
                using (Process.Start(new ProcessStartInfo(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),
                    "/select,\""+path+"\"") {UseShellExecute=false})) { }
            }
            catch (Exception ex) { ShowProblem("无法打开文件位置",ex); }
        }
        private void EndConfirmed(TaskRow r)
        {
            if (r==null) return;
            string reason=ProcessOps.Restriction(r);
            if (reason!=null) { ShowNotice(reason); return; }
            string title = r.Title.Length==0 ? "" : "\r\n窗口　" + (r.Title.Length>110 ? r.Title.Substring(0,110)+"…" : r.Title);
            var choice=MessageBox.Show(this, "确定要强制结束 "+r.Name+"（PID "+r.Pid+"）吗？"+title+
                "\r\n启动时间　"+Format.StartTime(r)+"\r\n\r\n该进程中尚未保存的工作可能会丢失。","结束任务",
                MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2);
            if (choice!=DialogResult.Yes) return;
            try { ProcessOps.End(r); ShowNotice("已请求结束 "+r.Name+"（PID "+r.Pid+"）"); }
            catch (Exception ex) { ShowProblem("未能结束任务",ex); }
            Request(true);
        }

        private void ShowProblem(string what, Exception ex)
        {
            var error=ex as System.ComponentModel.Win32Exception;
            string message=ex.Message;
            if (error!=null && error.NativeErrorCode==5) message="Windows 拒绝了访问，权限不足或进程受保护。";
            else if (error!=null && error.NativeErrorCode==87) message="进程已退出或无法访问，请刷新后重试。";
            MessageBox.Show(this,message,what,MessageBoxButtons.OK,MessageBoxIcon.Information);
        }
        private void Details(TaskRow r)
        {
            if (r==null) return;
            string path;
            try { path = ProcessOps.PathOf(r); }
            catch { path = "路径不可用，进程已退出或访问受限"; }
            string stamp=Current==null ? "—" : Current.When.ToString("HH:mm:ss");
            using (var dialog=new DetailWindow(r,path,stamp))
            {
                if (dialog.ShowDialog(this)==DialogResult.OK) Locate(r);
            }
        }
    }

    internal sealed class DetailWindow : Form
    {
        private void Caption(string text, int x,int y,int w,Font font,Color color)
        {
            Controls.Add(new Label { Text=text, Font=font, ForeColor=color, UseMnemonic=false, AutoEllipsis=true,
                TextAlign=ContentAlignment.MiddleLeft, Bounds=new Rectangle(Ui.D(x),Ui.D(y),Ui.D(w),Ui.D(26)) });
        }
        private void Field(string key, string val, int x, int y)
        {
            Caption(key,x,y,88,Ui.Small,Ui.Muted);
            Caption(val,x+90,y,174,Ui.Body,Ui.Ink);
        }
        private void CopyableText(string label, string val, int y)
        {
            Caption(label,24,y,520,Ui.Small,Ui.Muted);
            var box=new TextBox { ReadOnly=true, AccessibleName=label, Text=val, Font=Ui.Body, BackColor=Ui.Sheet, ForeColor=Ui.Ink,
                BorderStyle=BorderStyle.None, Multiline=true, ScrollBars=ScrollBars.Vertical, WordWrap=true, TabStop=true,
                Bounds=new Rectangle(Ui.D(26),Ui.D(y+28),Ui.D(530),Ui.D(46)) };
            Glass.NativeWidget(box,false);
            Controls.Add(box);
        }
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Glass.ThemeFrame(Handle);
        }
        public DetailWindow(TaskRow r,string path,string stamp)
        {
            Text="进程详情";
            StartPosition=FormStartPosition.CenterParent;
            FormBorderStyle=FormBorderStyle.FixedDialog;
            BackColor=Ui.Sheet;
            MaximizeBox=MinimizeBox=ShowInTaskbar=ShowIcon=false;
            AutoScaleMode=AutoScaleMode.None;
            ClientSize=new Size(Ui.D(580),Ui.D(455));
            Caption(r.Name+"   ·   PID "+r.Pid,24,16,408,Ui.Strong,Ui.Ink);
            Caption("采样 "+stamp,448,16,120,Ui.Small,Ui.Muted);
            Field("类型",Format.Kind(r),24,61); Field("启动时间",Format.StartTime(r),298,61);
            Field("CPU",Format.Percent(r.Cpu),24,93); Field("工作集",Format.Ram(r.Working),298,93);
            Field("读取",Format.Rate(r.Read),24,125); Field("写入",Format.Rate(r.Write),298,125);
            Field("线程数",r.Threads.ToString(),24,157); Field("句柄数",r.Handles.ToString(),298,157);
            Field("父进程 PID",r.Parent.ToString(),24,189); Field("专用字节",Format.Ram(r.Private),298,189);
            CopyableText("窗口标题",r.Title=="" ? "—" : r.Title,223);
            CopyableText("程序路径",path,301);
            var locate=new ActionButton("打开文件所在位置",Glyph.Arrow) { Active=true, Enabled=path.Length>2 && path[1]==':',
                DialogResult=DialogResult.OK, Bounds=new Rectangle(Ui.D(22),Ui.D(398),Ui.D(174),Ui.D(35)) };
            var close=new ActionButton("关闭",Glyph.None){ Active=true, DialogResult=DialogResult.Cancel,
                Bounds=new Rectangle(Ui.D(474),Ui.D(398),Ui.D(82),Ui.D(35)) };
            Controls.AddRange(new Control[]{locate,close});
            AcceptButton=CancelButton=close;
            ActiveControl=close;
        }
    }
}
