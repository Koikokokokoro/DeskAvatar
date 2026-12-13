using System.Diagnostics;
using System.Windows;

namespace DeskAvatar;

public partial class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // Auto-terminate any previous instance so WebView2 userDataDir never collides (0x800700AA)
        var me = Process.GetCurrentProcess();
        foreach (var proc in Process.GetProcessesByName(me.ProcessName))
        {
            if (proc.Id != me.Id)
            {
                try
                {
                    proc.Kill();
                    proc.WaitForExit(1500);
                }
                catch { }
            }
        }
        base.OnStartup(e);
    }
}
