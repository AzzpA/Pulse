using System;
using System.Windows.Forms;

namespace LightTask
{
    internal sealed partial class MainWindow
    {
        private bool parked;
        private int lastDelivery;
        private Timer idleTimer;

        private void ArmExpiry(int milliseconds)
        {
            if (idleTimer==null)
            {
                idleTimer=new Timer();
                idleTimer.Tick+=delegate {
                    idleTimer.Stop();
                    if (parked && (receiver==null || !TrayHost.ReleaseIfIdle(receiver.Handle,lastDelivery,ProcessOps.TrayPid))) Close();
                };
            }
            idleTimer.Interval=milliseconds;
            idleTimer.Start();
        }

        // Run between mouse-down and mouse-up. Creating the handles does not
        // show a window, take focus or start polling processes.
        internal bool PreparePanel()
        {
            parked=true;
            CreateHandle();
            receiver=new TrayReceiver(this);
            if (ProcessOps.TrayPid==0) return false;
            IntPtr editor=search.Input.Handle, list=grid.Handle;
            ArmExpiry(3000);
            return editor!=IntPtr.Zero && list!=IntPtr.Zero;
        }

        private void DismissPanel()
        {
            if (!trayManaged || !PanelMode || receiver==null) { Close(); return; }
            ParkPanel();
        }

        private void ParkPanel()
        {
            if (parked) return;
            parked=true;
            generation++;
            timer.Stop();
            awayTimer.Stop();
            noticeTimer.Stop();
            Hide();
            // Never make an old process selection actionable on the next open.
            ClearCommands();
            Current=null;
            reset=true;
            if (!reading) reader.ReleaseSnapshot();
            meters.ClearSnapshot();
            notice=statusError=grid.ErrorText="";
            keepOpen=fullPinned=pin.Active=false;
            pin.AccessibleName="固定";
            if (Paused) TogglePause();
            if (grid.Compact)
            {
                grid.ToggleDensity();
                density.Active=false;
                density.AccessibleName="切换到紧凑行高";
            }
            search.Input.Clear();
            grid.Model.Sort=Column.Memory;
            grid.Model.Descending=true;
            grid.Model.Expanded.Clear();
            foreach (var tab in tabs) { tab.Count=""; tab.AccessibleName=tab.Text; }
            SelectTab(0);
            Glass.Release();
            ArmExpiry(TrayHost.CacheMilliseconds);
        }

        private void ShowPrepared(bool full)
        {
            idleTimer.Stop();
            parked=false;
            Request(false);
            SetPanel(!full);
            Show();
            if (GetForegroundWindow()!=Handle) RaiseView();
            if (!grid.Focused) grid.Focus();
            timer.Start();
        }
    }
}
