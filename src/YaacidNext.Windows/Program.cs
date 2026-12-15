using System.Windows.Forms;

namespace YaacidNext.Windows;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new Form { Text = "YAACID-Next – vývojová kostra", Width = 480, Height = 240 });
    }
}
