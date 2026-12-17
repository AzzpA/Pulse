using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace LightTask
{
    // The resident side owns only a native message window and a notification
    // icon. The same EXE opens the WinForms UI on demand in a transient process.
    internal static class TrayHost
    {
        internal const string ClassName = "LightTask.QingZhou.Tray.1";
        internal const int Callback=0x8051, Command=0x8052, Ready=0x8053;
        internal const int Panel=1, Full=2, Toggle=3, Exit=4;
        private const int Prepare=5, Retire=0x8054;
        internal const int CacheMilliseconds=8000;
        private const int WmClose=0x10, WmDestroy=2, WmEndSession=0x16, WmTimer=0x113;
        private static readonly IntPtr Zero=IntPtr.Zero;
        private static readonly Procedure callback=Handle;
        private static IntPtr window, childWindow;
        private static ProcessInfo child;
        private static Notification icon;
        private static uint shellCreated;
        private static string file;
        private static int pending, attempts, delivery;
        private static bool installed;
        private const string DefaultTip="Pulse  ·  单击查看进程，右键打开菜单";
        private static bool hovering;
        private static long lastIdle,lastTotal;

        private delegate IntPtr Procedure(IntPtr w, uint msg, IntPtr wp, IntPtr lp);
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        private struct WndClass
        {
            public uint style;
            public Procedure proc;
            public int classBytes,windowBytes;
            public IntPtr instance, icon, cursor, background;
            public string menu, name;
        }
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        private struct Notification
        {
            public int size;
            public IntPtr owner;
            public int id, flags, message;
            public IntPtr icon;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string tip;
            public int state,mask;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=256)] public string info;
            public int version;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)] public string title;
            public int infoFlags;
            public Guid guid;
            public IntPtr balloon;
        }
        [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left,Top,Right,Bottom; }
        [StructLayout(LayoutKind.Sequential)] private struct IconKey { public int Size; public IntPtr Owner; public int Id; public Guid Guid; }
        [StructLayout(LayoutKind.Sequential,Size=64)] private struct MemoryStatus { public int Size,Load; }
        [StructLayout(LayoutKind.Sequential)] private struct Point { public int x,y; }
        [StructLayout(LayoutKind.Sequential)] private struct Message
        {
            public IntPtr window;
            public uint number;
            public IntPtr wp, lp;
            public int time;
            public Point position;
            public int extra;
        }
        [StructLayout(LayoutKind.Sequential,Size=104)] private struct Startup { public int size; }
        [StructLayout(LayoutKind.Sequential)] private struct ProcessInfo { public IntPtr process,thread; public int pid,tid; }

        [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern ushort RegisterClass(ref WndClass c);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern IntPtr CreateWindowEx(int extra,string cls,string name,
            uint style,int x,int y,int width,int height,IntPtr parent,IntPtr menu,IntPtr h,IntPtr param);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern IntPtr FindWindow(string cls,string title);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern uint RegisterWindowMessage(string value);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern IntPtr DefWindowProc(IntPtr w,uint msg,IntPtr wp,IntPtr lp);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern int GetMessage(out Message m,IntPtr w,int min,int max);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern IntPtr DispatchMessage(ref Message m);
        [DllImport("user32.dll")] private static extern bool TranslateMessage(ref Message m);
        [DllImport("user32.dll")] private static extern void PostQuitMessage(int code);
        [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr w);
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr w,int msg,IntPtr wp,IntPtr lp);
        [DllImport("user32.dll")] private static extern IntPtr SetTimer(IntPtr w,IntPtr id,uint ms,IntPtr fn);
        [DllImport("user32.dll")] private static extern bool KillTimer(IntPtr w,IntPtr id);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr w,out int pid);
        [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int pid);
        [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(IntPtr w);
        [DllImport("user32.dll")] private static extern IntPtr CreatePopupMenu();
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern bool AppendMenu(IntPtr menu,int flags,IntPtr id,string text);
        [DllImport("user32.dll")] private static extern int TrackPopupMenu(IntPtr menu,int flags,int x,int y,int r,IntPtr owner,IntPtr rect);
        [DllImport("user32.dll")] private static extern bool DestroyMenu(IntPtr menu);
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point pt);
        [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr h);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern int MessageBox(IntPtr w,string body,string title,int type);
        [DllImport("shell32.dll",CharSet=CharSet.Unicode)] private static extern uint ExtractIconEx(string path,int index,IntPtr large,out IntPtr small,uint count);
        [DllImport("shell32.dll",CharSet=CharSet.Unicode)] private static extern bool Shell_NotifyIcon(uint op,ref Notification data);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] private static extern int GetModuleFileName(IntPtr h,StringBuilder path,int capacity);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern bool CreateProcess(
            string path,StringBuilder cmd,IntPtr p,IntPtr t,bool inherit,uint flags,IntPtr env,string dir,ref Startup start,out ProcessInfo pi);
        [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(IntPtr h,uint ms);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);

        [DllImport("shell32.dll")] private static extern int Shell_NotifyIconGetRect(ref IconKey key,out Rect bounds);
        [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out long idle,out long kernel,out long user);
        [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

        // The first mouse move starts a short measurement. Never poll all processes
        // in the tray host. The timer stops as soon as the cursor leaves the icon.
        private static void SetTip(string text)
        {
            if (!installed || text==icon.tip) return;
            var change=icon;
            change.flags=4;
            change.tip=text;
            if (Shell_NotifyIcon(1,ref change)) icon.tip=text;
        }
        private static void BeginHover()
        {
            if (!installed || hovering) return;
            long kernel,user;
            if (!GetSystemTimes(out lastIdle,out kernel,out user)) return;
            lastTotal=kernel+user;
            hovering=SetTimer(window,(IntPtr)2,260,Zero)!=Zero;
        }
        private static void StopHover()
        {
            if (!hovering) return;
            KillTimer(window,(IntPtr)2);
            hovering=false;
            SetTip(DefaultTip);
        }
        internal static string UsageTip(long idle,long total,int load)
        {
            if (total<=0 || idle<0 || load<0 || load>100) return DefaultTip;
            long cpu=Math.Max(0,100-(idle*100+total/2)/total);
            return "Pulse   ·   CPU "+cpu+"%   ·   内存 "+load+"%";
        }
        private static void RefreshHover()
        {
            if (!hovering) return;
            var key=new IconKey {Size=Marshal.SizeOf(typeof(IconKey)),Owner=window,Id=1};
            var memory=new MemoryStatus {Size=64};
            Rect r;
            Point p;
            long idle,kernel,user;
            if (!installed || !GetCursorPos(out p) || Shell_NotifyIconGetRect(ref key,out r)!=0 ||
                p.x<r.Left || p.x>=r.Right || p.y<r.Top || p.y>=r.Bottom ||
                !GetSystemTimes(out idle,out kernel,out user) || !GlobalMemoryStatusEx(ref memory))
            {
                StopHover();
                return;
            }
            SetTip(UsageTip(idle-lastIdle,kernel+user-lastTotal,memory.Load));
            lastIdle=idle;
            lastTotal=kernel+user;
            if (SetTimer(window,(IntPtr)2,1000,Zero)==Zero) StopHover();
        }

        private static bool AddIcon()
        {
            icon.version=0;
            icon.tip=DefaultTip;
            if (!Shell_NotifyIcon(0,ref icon)) return false;
            installed=true;
            attempts=0;
            KillTimer(window,(IntPtr)1);
            return true;
        }
        private static void DropIcon()
        {
            if (installed) Shell_NotifyIcon(2,ref icon);
            installed=false;
        }
        private static bool Owns(IntPtr w)
        {
            int pid;
            return w!=Zero && child.pid!=0 && GetWindowThreadProcessId(w,out pid)!=0 && child.pid==pid;
        }
        private static bool Alive()
        {
            if (child.process==Zero) return false;
            if (WaitForSingleObject(child.process,0)==258) return true;
            CloseHandle(child.process);
            child=default(ProcessInfo);
            childWindow=Zero;
            return false;
        }
        private static void Deliver(int cmd)
        {
            PostMessage(childWindow,Command,(IntPtr)cmd,(IntPtr)(++delivery));
        }
        // Only discard a hidden worker if no newer click was sent to it.
        // The host serializes expiry and clicks, even at the timeout boundary.
        internal static bool ReleaseIfIdle(IntPtr sender,int lastDelivery,int trayPid)
        {
            IntPtr host=FindWindow(ClassName,null);
            int owner;
            return host!=Zero && GetWindowThreadProcessId(host,out owner)!=0 && owner==trayPid &&
                PostMessage(host,Retire,sender,(IntPtr)lastDelivery);
        }

        private static void OpenView(int cmd)
        {
            if (Alive())
            {
                if (cmd==Prepare) return;
                AllowSetForegroundWindow(child.pid);
                if (Owns(childWindow)) Deliver(cmd);
                else pending=cmd;
                return;
            }
            var start=new Startup { size=Marshal.SizeOf(typeof(Startup)) };
            string arg=cmd==Prepare ? "--view-ready" : cmd==Full ? "--view-full" : "--view-panel";
            var line=new StringBuilder("\""+file+"\" "+arg);
            pending=delivery=0;
            if (!CreateProcess(file,line,Zero,Zero,false,0,Zero,null,ref start,out child))
            {
                if (cmd==Prepare) return; // Button-up retries the normal launch.
                int error=Marshal.GetLastWin32Error();
                MessageBox(window,"无法打开任务列表。Windows 错误 "+error,"Pulse",0x30);
                return;
            }
            CloseHandle(child.thread);
            AllowSetForegroundWindow(child.pid);
        }

        // Only a window belonging to the UI process we started can attach.
        internal static int Attach(IntPtr ui)
        {
            IntPtr host=FindWindow(ClassName,null);
            int pid;
            if (host==Zero || GetWindowThreadProcessId(host,out pid)==0) return 0;
            PostMessage(host,Ready,ui,Zero);
            return pid;
        }

        private static void Menu()
        {
            Point p;
            GetCursorPos(out p);
            IntPtr menu=CreatePopupMenu();
            int choice;
            try
            {
                AppendMenu(menu,0,(IntPtr)Panel,"打开快捷面板");
                AppendMenu(menu,0,(IntPtr)Full,"打开完整窗口");
                AppendMenu(menu,0x800,Zero,null);
                AppendMenu(menu,0,(IntPtr)Exit,"退出 Pulse");
                SetForegroundWindow(window);
                choice=TrackPopupMenu(menu,0x100|0x02|0x08|0x20,p.x,p.y,0,window,Zero);
                PostMessage(window,0,Zero,Zero);
            }
            finally { DestroyMenu(menu); }
            if (choice==Exit) PostMessage(window,WmClose,Zero,Zero);
            else if (choice==Panel || choice==Full) OpenView(choice);
        }
        private static IntPtr Handle(IntPtr w,uint msg,IntPtr wp,IntPtr lp)
        {
            if (shellCreated!=0 && msg==shellCreated)
            {
                installed=false;
                StopHover();
                if (!AddIcon()) SetTimer(w,(IntPtr)1,1000,Zero);
                return Zero;
            }
            switch (msg)
            {
                case Callback:
                    if (wp!=(IntPtr)1) return Zero;
                    if (lp==(IntPtr)0x200) BeginHover(); // WM_MOUSEMOVE
                    if (lp==(IntPtr)0x201) OpenView(Prepare); // WM_LBUTTONDOWN, no activation
                    if (lp==(IntPtr)0x202) OpenView(Toggle); // WM_LBUTTONUP
                    if (lp==(IntPtr)0x205) Menu();          // WM_RBUTTONUP
                    return Zero;
                case Ready:
                    if (Alive() && Owns(wp))
                    {
                        childWindow=wp;
                        if (pending!=0) { Deliver(pending); pending=0; }
                    }
                    return Zero;
                case Retire:
                    if (wp==childWindow && lp==(IntPtr)delivery && Alive() && Owns(wp))
                    {
                        PostMessage(wp,WmClose,Zero,Zero);
                        CloseHandle(child.process);
                        child=default(ProcessInfo);
                        childWindow=Zero;
                    }
                    return Zero;
                case Command:
                    if (wp==(IntPtr)Full || wp==(IntPtr)Panel || wp==(IntPtr)Toggle) OpenView((int)wp);
                    return Zero;
                case WmTimer:
                    if (wp==(IntPtr)2) { RefreshHover(); return Zero; }
                    if (wp==(IntPtr)1 && !installed && !AddIcon() && ++attempts>=12)
                    {
                        KillTimer(w,(IntPtr)1);
                        MessageBox(w,"系统托盘暂时不可用。请等任务栏恢复后重新打开 Pulse。","Pulse",0x30);
                        PostMessage(w,WmClose,Zero,Zero);
                    }
                    return Zero;
                case WmEndSession:
                    if (wp!=Zero) DropIcon();
                    return Zero;
                case WmClose:
                    StopHover();
                    if (Alive() && Owns(childWindow)) PostMessage(childWindow,WmClose,Zero,Zero);
                    DropIcon();
                    DestroyWindow(w);
                    return Zero;
                case WmDestroy:
                    PostQuitMessage(0);
                    return Zero;
                default: return DefWindowProc(w,msg,wp,lp);
            }
        }

        internal static bool Run(string arg)
        {
            bool first;
            using (var guard=new Mutex(true,@"Local\LightTask.QingZhou.Tray.1",out first))
            {
                if (!first)
                {
                    IntPtr other=Zero;
                    for (int i=0;i<30 && other==Zero;i++)
                    {
                        other=FindWindow(ClassName,null);
                        if (other==Zero) Thread.Sleep(25);
                    }
                    if (other==Zero) return false;
                    int pid;
                    GetWindowThreadProcessId(other,out pid);
                    AllowSetForegroundWindow(pid);
                    if (arg!="--tray") PostMessage(other,Command,(IntPtr)(arg=="--full"?Full:Panel),Zero);
                    return true;
                }
                var path=new StringBuilder(32768);
                if (GetModuleFileName(Zero,path,path.Capacity)==0) return false;
                file=path.ToString();
                var cls=new WndClass { name=ClassName, proc=callback, instance=GetModuleHandle(null) };
                if (RegisterClass(ref cls)==0) return false;
                window=CreateWindowEx(0x80,ClassName,"Pulse 托盘",0x80000000,0,0,0,0,Zero,Zero,cls.instance,Zero);
                if (window==Zero) return false;
                shellCreated=RegisterWindowMessage("TaskbarCreated");
                icon=new Notification { size=Marshal.SizeOf(typeof(Notification)), owner=window, id=1,
                    flags=7, message=Callback, tip=DefaultTip };
                try
                {
                    if (ExtractIconEx(file,0,Zero,out icon.icon,1)!=1 || icon.icon==Zero) return false;
                    if (!AddIcon()) SetTimer(window,(IntPtr)1,1000,Zero);
                    if (arg!="--tray") OpenView(arg=="--full" ? Full : Panel);
                    Message message;
                    while (GetMessage(out message,Zero,0,0)>0)
                    {
                        TranslateMessage(ref message);
                        DispatchMessage(ref message);
                    }
                    return true;
                }
                finally
                {
                    DropIcon();
                    if (icon.icon!=Zero) DestroyIcon(icon.icon);
                    if (child.process!=Zero) CloseHandle(child.process);
                    guard.ReleaseMutex();
                }
            }
        }
    }
}
