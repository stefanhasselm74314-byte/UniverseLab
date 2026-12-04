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
                var row = ProjectAtlas.Summarize(new ArchiveEntry { Id="a", Title="Hyperzeit" },
                    [new VisibleMessage("user","Korrektur: Die Zeitangabe wurde angepasst.",0)],null,default);
                var other = ProjectAtlas.Summarize(new ArchiveEntry { Id="b", Title="Speiseplan" },
                    [new VisibleMessage("user","Das Rezept wurde getestet.",0)],null,default);
                using var atlas = new AtlasWindow([row,other],0);
                atlas.Shown += (_,_) => atlas.BeginInvoke(new Action(() => {
                    var filter=(ComboBox)atlas.Controls.Find("Themen",true).Single();
                    var chats=(ListBox)atlas.Controls.Find("Chats",true).Single();
                    filter.SelectedIndex=filter.FindStringExact("Küche (1)");
                    if (chats.Items.Count!=1 || !ReferenceEquals(chats.SelectedItem,other)) { atlas.Close(); return; }
                    var open=(Button)atlas.Controls.Find("Original",true).Single();
                    if (open.Enabled) open.PerformClick(); else atlas.Close();
                }));
                if (atlas.ShowDialog(main)!=DialogResult.OK || atlas.Source is not { } target ||
                    target.Chat.Chat.Id!="b" || target.Passage.Number!=1) return 1;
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
