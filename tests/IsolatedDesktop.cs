using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

// Run before any WinForms initialization. Never switch the input desktop
// and never fall back to a visible test when isolation is unavailable.
internal static class IsolatedDesktop
{
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    private static extern IntPtr CreateDesktop(string name,IntPtr device,IntPtr mode,int flags,int access,IntPtr security);
    [DllImport("user32.dll",SetLastError=true)] private static extern bool SetThreadDesktop(IntPtr handle);
    [DllImport("user32.dll")] private static extern IntPtr GetThreadDesktop(int id);
    [DllImport("kernel32.dll")] private static extern int GetCurrentThreadId();
    [DllImport("user32.dll",SetLastError=true,CharSet=CharSet.Unicode)]
    private static extern bool GetUserObjectInformation(IntPtr h,int index,StringBuilder s,int length,out int needed);
    [DllImport("user32.dll")] private static extern bool CloseDesktop(IntPtr h);

    public static void Enter()
    {
        var name="PulseTest-"+Guid.NewGuid().ToString("N");
        // Create windows, menus, and read/write objects only on the new desktop.
        IntPtr desktop=CreateDesktop(name,IntPtr.Zero,IntPtr.Zero,0,0x87,IntPtr.Zero);
        if (desktop==IntPtr.Zero) throw new Win32Exception();
        if (!SetThreadDesktop(desktop))
        {
            var error=new Win32Exception();
            CloseDesktop(desktop);
            throw error;
        }
        int bytes;
        var current=new StringBuilder(128);
        var attached=GetThreadDesktop(GetCurrentThreadId());
        if (!GetUserObjectInformation(attached,2,current,current.Capacity*2,out bytes) || current.ToString()!=name)
            throw new InvalidOperationException("Private desktop not verified. No UI test was run.");
        // The OS releases the thread's desktop handle on process exit.
        Console.WriteLine("PASS private desktop verified before creating controls");
    }
}
