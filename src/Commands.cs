using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace LightTask
{
    internal sealed partial class MainWindow
    {
        // These actions share one window handle. Only the native editor, grid
        // and graphs have to be moved by Windows during the panel transition.
        private readonly List<ActionButton> commands=new List<ActionButton>();
        private ActionButton hotCommand,pressedCommand,keyCommand;

        private void AddCommands(params ActionButton[] buttons)
        {
            foreach (var b in buttons)
            {
                b.Surface=this;
                commands.Add(b);
            }
        }

        private void DrawCommands(Graphics g,Rectangle clip)
        {
            foreach (var b in commands)
                if (b.Visible && b.Bounds.IntersectsWith(clip))
                    b.DrawOn(g,b==hotCommand,b==pressedCommand && b==hotCommand,b==keyCommand && ContainsFocus);
        }

        private ActionButton CommandAt(Point p)
        {
            foreach (var b in commands)
                if (b.Visible && b.Bounds.Contains(p)) return b;
            return null;
        }

        private void SetHint(ActionButton button,string text)
        {
            button.Hint=text;
            if (hotCommand==button) tips.SetToolTip(this,text);
        }

        private static void ChangeCommand(ref ActionButton current,ActionButton next)
        {
            if (current==next) return;
            if (current!=null) current.Invalidate();
            current=next;
            if (current!=null) current.Invalidate();
        }

        private void SetHot(ActionButton button)
        {
            if (button==hotCommand) return;
            ChangeCommand(ref hotCommand,button);
            Cursor=button!=null && button.Enabled ? Cursors.Hand : Cursors.Default;
            tips.SetToolTip(this,button==null ? null : button.Hint);
        }
        private void SetPressed(ActionButton button) { ChangeCommand(ref pressedCommand,button); }
        private void SetKeyCommand(ActionButton button) { ChangeCommand(ref keyCommand,button); }
        private void ClearCommands()
        {
            SetPressed(null);
            SetHot(null);
            SetKeyCommand(null);
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            SetHot(CommandAt(e.Location));
        }
        protected override void OnMouseLeave(EventArgs e)
        {
            SetHot(null);
            base.OnMouseLeave(e);
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button!=MouseButtons.Left) return;
            SetKeyCommand(null);
            var b=CommandAt(e.Location);
            if (b==null || !b.Enabled) return;
            SetHot(b);
            SetPressed(b);
            Capture=true;
        }

        private void ReleaseCommand(MouseEventArgs e)
        {
            var b=pressedCommand;
            if (e.Button!=MouseButtons.Left || b==null) return;
            SetPressed(null);
            Capture=false;
            if (b==CommandAt(e.Location) && b.Enabled) b.PerformClick();
        }

        private bool HandleCommandKey(Keys key)
        {
            if (keyCommand!=null && (key==Keys.Space || key==Keys.Enter))
            {
                keyCommand.PerformClick();
                return true;
            }
            if (key!=Keys.Tab && key!=(Keys.Tab|Keys.Shift)) return false;
            var order=new List<Control> {search,grid};
            foreach (var b in commands)
                if (b.Visible && b.Enabled && b.TabStop) order.Add(b);
            order.Sort((a,b)=>a.TabIndex.CompareTo(b.TabIndex));
            Control current=keyCommand;
            if (search.ContainsFocus) current=search;
            if (grid.ContainsFocus) current=grid;
            int i=order.IndexOf(current);
            int step=key==Keys.Tab ? 1 : -1;
            Control next=order[(i+step+order.Count)%order.Count];
            if (next==search) search.Input.Focus();
            else if (next==grid) grid.Focus();
            else
            {
                ActiveControl=null;
                SetKeyCommand((ActionButton)next);
            }
            return true;
        }

        // Include the windowless commands alongside regular child controls in
        // the accessibility tree, with live labels, states and screen bounds.
        protected override AccessibleObject CreateAccessibilityInstance()
        {
            return new WindowAccess(this);
        }
        private sealed class WindowAccess : ControlAccessibleObject
        {
            private readonly MainWindow view;
            public WindowAccess(MainWindow window) : base(window) { view=window; }
            public override int GetChildCount() { return view.Controls.Count+view.commands.Count; }
            public override AccessibleObject GetChild(int index)
            {
                if (index<0 || index>=GetChildCount()) return null;
                if (index<view.Controls.Count) return view.Controls[index].AccessibilityObject;
                return new CommandAccess(view.commands[index-view.Controls.Count]);
            }
            public override AccessibleObject HitTest(int x,int y)
            {
                var b=view.CommandAt(view.PointToClient(new Point(x,y)));
                return b==null ? base.HitTest(x,y) : new CommandAccess(b);
            }
            public override AccessibleObject GetFocused()
            {
                return view.keyCommand==null ? base.GetFocused() : new CommandAccess(view.keyCommand);
            }
        }
        private sealed class CommandAccess : AccessibleObject
        {
            private readonly ActionButton command;
            public CommandAccess(ActionButton button) { command=button; }
            public override AccessibleObject Parent { get { return command.Surface.AccessibilityObject; } }
            public override string Name { get { return command.AccessibleName; } }
            public override string Description { get { return command.Hint; } }
            public override AccessibleRole Role { get { return command.IsSwitch ? AccessibleRole.CheckButton : AccessibleRole.PushButton; } }
            public override Rectangle Bounds { get { return command.Visible ? command.Surface.RectangleToScreen(command.Bounds) : Rectangle.Empty; } }
            public override AccessibleStates State
            {
                get
                {
                    if (!command.Visible || !command.Surface.Visible) return AccessibleStates.Invisible;
                    var state=command.Enabled ? AccessibleStates.Focusable : AccessibleStates.Unavailable;
                    if (command.Active) state|=command.IsSwitch ? AccessibleStates.Checked : AccessibleStates.Pressed;
                    if (command==command.Surface.keyCommand) state|=AccessibleStates.Focused;
                    return state;
                }
            }
            public override string DefaultAction { get { return "按下"; } }
            public override void DoDefaultAction()
            {
                var view=command.Surface;
                if (view.IsHandleCreated) view.BeginInvoke((Action)delegate {
                    if (view.Visible && view.Enabled && command.Visible && command.Enabled) command.PerformClick();
                });
            }
        }
    }
}
