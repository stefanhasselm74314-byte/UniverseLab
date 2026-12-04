using System.Windows.Forms;

namespace UniverseLab.ChatArchiv.Win11;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Contains("--ui-test",StringComparer.OrdinalIgnoreCase))
        {
            ApplicationConfiguration.Initialize();
            string temp=Path.Combine(Path.GetTempPath(),"ChatArchiv-Fenstertest-"+Guid.NewGuid().ToString("N"));
            try
            {
                using var main=new MainWindow(new ArchiveStore(temp));
                main.Show();
                Application.DoEvents();
                if (!main.Visible || !main.IsHandleCreated) return 1;
                main.Close();
                return 0;
            }
            finally { if (Directory.Exists(temp)) Directory.Delete(temp,true); }
        }
        if (args.Contains("--self-test", StringComparer.OrdinalIgnoreCase))
            return SmokeTests.Run();

        ApplicationConfiguration.Initialize();
        Application.Run(new MainWindow());
        return 0;
    }
}
