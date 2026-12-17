using System;
using System.Windows.Forms;
using Microsoft.Win32;

namespace LightTask
{
    internal enum StartupState { Off, On, Blocked, Conflict, Unavailable }

    // The existing per-user Run value is the setting. Never cache a second copy
    // in Preferences, silently change another app's command, or change OS approval.
    internal static class StartupSetting
    {
        internal static string RunPath=@"Software\Microsoft\Windows\CurrentVersion\Run";
        internal static string ApprovalPath=@"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        private const string Name="Pulse";
        internal static string Command {get {return "\""+Application.ExecutablePath+"\" --tray";}}

        private static StartupState Inspect(RegistryKey run)
        {
            object value=run==null ? null : run.GetValue(Name,null,RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (value==null) return StartupState.Off;
            if (!string.Equals(value as string,Command,StringComparison.OrdinalIgnoreCase)) return StartupState.Conflict;
            using (var approved=Registry.CurrentUser.OpenSubKey(ApprovalPath))
            {
                var bytes=approved==null ? null : approved.GetValue(Name) as byte[];
                if (bytes!=null && bytes.Length>0 && (bytes[0]==3 || bytes[0]==7)) return StartupState.Blocked;
            }
            return StartupState.On;
        }

        internal static StartupState Read() { return Access(null); }
        internal static StartupState Set(bool enable) { return Access(enable); }
        private static StartupState Access(bool? enable)
        {
            try
            {
                using (var run=enable==true ? Registry.CurrentUser.CreateSubKey(RunPath) :
                    Registry.CurrentUser.OpenSubKey(RunPath,enable.HasValue))
                {
                    var before=Inspect(run);
                    if (!enable.HasValue || before==StartupState.Conflict) return before;
                    if (enable.Value && before==StartupState.Off)
                    {
                        if (Command.Length>260) return StartupState.Unavailable;
                        run.SetValue(Name,Command,RegistryValueKind.String);
                    }
                    else if (!enable.Value && before!=StartupState.Off) run.DeleteValue(Name,false);
                    return Inspect(run);
                }
            }
            catch (System.IO.IOException) {}
            catch (UnauthorizedAccessException) {}
            catch (System.Security.SecurityException) {}
            return StartupState.Unavailable;
        }
    }
}
