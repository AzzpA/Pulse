using System;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyTitle("Pulse")]
[assembly: AssemblyDescription("本地进程与资源监视器")]
[assembly: AssemblyProduct("Pulse")]
[assembly: AssemblyVersion("1.5.2.0")]
[assembly: AssemblyFileVersion("1.5.2.0")]

namespace LightTask
{
    internal static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            string arg=args.Length==0 ? "" : args[0];
            if (arg=="--view-ready") RunView(true,true,true);
            else if (arg=="--view-panel" || arg=="--view-full") RunView(true,arg=="--view-panel");
            else if (!TrayHost.Run(arg)) RunView(false,false);
        }

        private static void RunView(bool managed, bool quick, bool prepare=false)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (var main=new MainWindow(managed,quick))
            {
                if (!prepare) { Application.Run(main); return; }
                // A cancelled press must never show or activate the panel.
                main.FormClosed+=delegate { Application.ExitThread(); };
                if (main.PreparePanel()) Application.Run();
            }
        }
    }
}
