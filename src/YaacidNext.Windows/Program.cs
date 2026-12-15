namespace YaacidNext.Windows;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        using var mutex = new Mutex(true, @"Local\YaacidNext."+System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value,out bool first);
        if (!first) return;
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm(args.Contains("--tray",StringComparer.Ordinal)));
        GC.KeepAlive(mutex);
    }
}
