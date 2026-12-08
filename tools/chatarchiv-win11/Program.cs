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
                var store = new ArchiveStore(temp);
                string source = Path.Combine(temp,"conversations-ui.json");
                File.WriteAllText(source, """
                    [{"id":"ui","title":"Modellbericht","current_node":"c","mapping":{
                      "a":{"message":{"author":{"role":"user"},"content":{"content_type":"text","parts":["Erster Beitrag"]}}},
                      "b":{"parent":"a","message":{"author":{"role":"assistant"},"content":{"content_type":"text","parts":["Prüfung\r\nErster Zielpunkt hier."]}}},
                      "c":{"parent":"b","message":{"author":{"role":"user"},"content":{"content_type":"text","parts":["Zweiter ZIELPUNKT hier."]}}}
                    }}]
                    """);
                Task.Run(() => store.ImportAsync([source])).GetAwaiter().GetResult();
                string copied = "";
                string beleg = Path.Combine(temp,"Prüfbeleg.txt");
                string invalid = Path.Combine(temp,"Ungültig.txt");
                File.WriteAllText(invalid,"Ohne Quellenangabe");
                string backupPath = Path.Combine(temp,"Test-Vollbackup.zip");
                SmokeTests.WriteInventoryFixture(backupPath);
                store.RememberBackupAsync(backupPath).GetAwaiter().GetResult();
                bool batch = false;
                using var main=new MainWindow(store, value => copied=value, () => copied,
                    name => name == null && batch ? [invalid,beleg] : [beleg]);
                int exitCode = 1;
                main.Shown += async (_,_) =>
                {
                    try
                    {
                        if (!main.Visible || !main.IsHandleCreated) return;
                        var toolbar = (FlowLayoutPanel)main.Controls.Find("Werkzeugleiste",true).Single();
                        var savedSize = main.Size;
                        foreach (int width in new[]{900,1280,1860})
                        {
                            main.Width = width;
                            main.PerformLayout();
                            toolbar.PerformLayout();
                            if (toolbar.Controls.Cast<Control>().Any(c=>!toolbar.ClientRectangle.Contains(c.Bounds)))
                                throw new Exception($"Werkzeugleiste bei Fensterbreite {width} abgeschnitten.");
                        }
                        main.Size = savedSize;
                        if (!await CheckRecentBackup(main)) return;
                        using (var sample = AndroidFullBackup.Open(backupPath,default))
                        {
                            string csv = Path.Combine(temp,"Vergleich-Fenstertest.csv");
                            using var overview = new BackupComparisonWindow(sample,sample,BackupComparison.Compare(sample,sample,default),()=>csv);
                            overview.Show(main);
                            ((Button)overview.Controls.Find("BestandCSV",true).Single()).PerformClick();
                            await overview.ExportCompletion.WaitAsync(TimeSpan.FromSeconds(15));
                            if (!File.ReadAllText(csv).Contains("Keine Unterschiede") || !overview.Enabled) return;
                            overview.Close();
                        }
                        VisibleMessage first = new("user","Erster Text",0), second = new("assistant","Zweiter Text",0);
                        ComparisonReport Report(MessageComparison delta) {
                            var chat = new ArchiveEntry { Id="gui-test",Title="Fenstertest" };
                            return new(new ChatChange(chat,chat,"Test"),backupPath,backupPath,delta);
                        }
                        using (var diff = new MessageComparisonWindow(Report(MessageComparison.Compare([first],[second with { Body="Neuer erster Text" },second]))))
                        {
                            diff.Show(main);
                            var selector = (ComboBox)diff.Controls.Find("JetztAuswahl",true).Single();
                            selector.SelectedIndex = 1;
                            if (selector.Items.Count != 2 || diff.Controls.Find("VorherText",true).Single().Text != first.Body ||
                                diff.Controls.Find("JetztText",true).Single().Text != second.Body) return;
                            diff.Close();
                        }
                        var anchor = first with { Body="Gleicher Mittelteil" };
                        using (var diff = new MessageComparisonWindow(Report(MessageComparison.Compare(
                            [first,anchor,second],[first with { Body="Neu A" },anchor,second with { Body="Neu B" }]))))
                        {
                            diff.Show(main);
                            var sections = (ComboBox)diff.Controls.Find("Abschnitte",true).Single();
                            var save = diff.Controls.Find("BerichtSpeichern",true).Single();
                            if (sections.Items.Count!=2 || !save.Visible || !save.Enabled) return;
                            sections.SelectedIndex=1;
                            if (diff.Controls.Find("VorherText",true).Single().Text!=second.Body ||
                                diff.Controls.Find("JetztText",true).Single().Text!="Neu B") return;
                            diff.Close();
                        }
                        if (!await CheckNavigation(main,() => copied,beleg)) return;
                        batch = true;
                        if (!await CheckBatch(main)) return;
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
                            target.Chat.Chat.Id!="b" || target.Passage.Number!=1) return;
                        exitCode = 0;
                    }
                    catch (Exception error) { Console.Error.WriteLine(error); }
                    finally { main.Close(); }
                };
                Application.Run(main);
                return exitCode;
            }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
            finally { if (Directory.Exists(temp)) Directory.Delete(temp,true); }
        }
        if (args.Contains("--self-test", StringComparer.OrdinalIgnoreCase))
            return SmokeTests.Run();

        ApplicationConfiguration.Initialize();
        Application.Run(new MainWindow());
        return 0;
    }

    private static async Task<bool> CheckRecentBackup(MainWindow main)
    {
        var toolbar = main.Controls.Find("Werkzeugleiste", true).Single();
        var button = toolbar.Controls.OfType<Button>().Single(b => b.Text == "Letztes Vollbackup öffnen");
        if (!button.Visible || !button.Enabled) return false;
        bool opened = false;
        using var timer = new System.Windows.Forms.Timer { Interval=50 };
        timer.Tick += (_,_) => {
            var child = Application.OpenForms.OfType<MainWindow>().FirstOrDefault(w => w != main && w.Visible);
            if (child == null) return;
            timer.Stop();
            try
            {
                var filter = (ComboBox)child.Controls.Find("Chatkategorie",true).Single();
                var list = (ListBox)child.Controls.Find("Gespräche",true).Single();
                var inventory = (Label)child.Controls.Find("Sicherungsbestand",true).Single();
                int[] expectedCounts = [509,68,441,2];
                for (int i = 0; i < expectedCounts.Length; i++)
                {
                    filter.SelectedIndex = i;
                    if (list.Items.Count != expectedCounts[i] || !inventory.Visible ||
                        inventory.Text != "Gesamtbestand · 509 aktive Chats · 68 UniverseLab · 441 weitere Chats"
                            + Environment.NewLine + "Papierkorb: 2 · Altversionen: 0 · Registereinträge: 0") return;
                }
                opened = child.Text.EndsWith("Android-Vollbackup", StringComparison.Ordinal);
            }
            finally { child.Close(); }
        };
        timer.Start();
        button.PerformClick();
        await main.BackupOpenCompletion.WaitAsync(TimeSpan.FromSeconds(15));
        return opened && button.Enabled;
    }

    private static async Task<bool> CheckBatch(MainWindow main)
    {
        bool selected = false;
        using var timer = new System.Windows.Forms.Timer { Interval=50 };
        timer.Tick += (_,_) => {
            var dialog = Application.OpenForms.OfType<CitationBatchWindow>().FirstOrDefault();
            if (dialog == null || !dialog.Visible) return;
            timer.Stop();
            try
            {
                var list = (ListView)dialog.Controls.Find("Belege",true).Single();
                var open = (Button)dialog.Controls.Find("Quelle",true).Single();
                if (!dialog.Controls.Find("Bericht",true).Single().Enabled || list.Items.Count != 2 || open.Enabled || list.Items[0].SubItems[1].Text != "Unbestätigt") return;
                list.Items[0].Selected = false;
                list.Items[1].Selected = true;
                if (!open.Enabled || list.Items[1].SubItems[1].Text != "Bestätigt") return;
                var filter = (CheckBox)dialog.Controls.Find("NurUnbestaetigte",true).Single();
                filter.Checked = true;
                if (list.Items.Count != 1 || open.Enabled || list.Items[0].SubItems[1].Text != "Unbestätigt") return;
                filter.Checked = false;
                if (list.Items.Count != 2 || list.SelectedIndices.Count != 1 || list.SelectedIndices[0] != 0) return;
                list.Items[0].Selected = false;
                list.Items[1].Selected = true;
                open.PerformClick();
                selected = dialog.DialogResult == DialogResult.OK;
            }
            finally { if (!selected) dialog.Close(); }
        };
        timer.Start();
        IEnumerable<Control> Children(Control c) => c.Controls.Cast<Control>().SelectMany(k=>Children(k).Prepend(k));
        Children(main).OfType<Button>().Single(b=>b.Text=="Belegdatei prüfen").PerformClick();
        await main.CitationCompletion.WaitAsync(TimeSpan.FromSeconds(15));
        return selected && ((RichTextBox)main.Controls.Find("Originaltext",true).Single()).Text.Contains("Erster Zielpunkt");
    }

    private static async Task<bool> CheckNavigation(MainWindow main, Func<string> copied,string file)
    {
        IEnumerable<Control> Descendants(Control c) => c.Controls.Cast<Control>()
            .SelectMany(child => Descendants(child).Prepend(child));
        Button ButtonWith(string label) => Descendants(main).OfType<Button>().Single(b => b.Text == label);
        var query = Descendants(main).OfType<TextBox>().Single();
        var reader = (RichTextBox)main.Controls.Find("Originaltext",true).Single();
        bool Fail(string stage)
        {
            Console.Error.WriteLine($"Navigation: {stage}; Auswahl={reader.SelectedText}, Text={reader.Text}, Suchfeld={query.Text}, Status={string.Join(" | ",Descendants(main).OfType<Label>().Select(l=>l.Text))}");
            return false;
        }
        async Task Submit(string text)
        {
            query.Text = text;
            ButtonWith("Volltext suchen").PerformClick();
            await main.SearchCompletion.WaitAsync(TimeSpan.FromSeconds(15));
        }

        await Submit("Zielpunkt");
        if (reader.SelectedText != "Zielpunkt") return Fail($"erste Markierung [{Convert.ToHexString(System.Text.Encoding.UTF8.GetBytes(reader.SelectedText))}]");
        if (!reader.Text.Contains("Erster Zielpunkt")) return Fail("erster Originaltext");
        var context = ButtonWith("Kontext zeigen");
        if (!context.Enabled || !context.Visible || !context.CanSelect) return Fail($"Kontextschalter bereit: {context.Enabled}/{context.Visible}/{context.CanSelect}");
        context.PerformClick();
        if (!reader.Text.Contains("Erster Beitrag") || !reader.Text.Contains("Zweiter ZIELPUNKT") || reader.SelectedText != "Zielpunkt") return Fail("Kontext und Markierung · Schalter " + context.Text);
        ButtonWith("Beleg kopieren").PerformClick();
        string citation = copied();
        if (!citation.Contains("Chat-ID: ui") || !citation.Contains("Beitrag: 2 von 3") ||
            !citation.Contains("Rolle: Assistent") || !citation.EndsWith("Prüfung\r\nErster Zielpunkt hier.",StringComparison.Ordinal) ||
            citation.Contains("Zweiter ZIELPUNKT") || citation.Contains("Erster Beitrag")) return Fail("Belegtext");
        ButtonWith("Beleg speichern").PerformClick();
        await main.CitationCompletion.WaitAsync(TimeSpan.FromSeconds(15));
        if (await File.ReadAllTextAsync(file) != citation) return Fail("Belegdatei speichern");
        ButtonWith("Kontext ausblenden").PerformClick();
        if (ButtonWith("Zurück").Enabled) return Fail("Zurück am Anfang aktiv");
        ButtonWith("Weiter").PerformClick();
        if (reader.SelectedText != "ZIELPUNKT" || ButtonWith("Weiter").Enabled) return Fail("zweiter Treffer");
        ButtonWith("Ganzer Chat").PerformClick();
        if (!reader.Text.Contains("Erster Beitrag")) return Fail("ganzer Chat");
        ButtonWith("Zur Fundstelle").PerformClick();
        if (reader.SelectedText != "ZIELPUNKT") return Fail("Fundstelle wieder öffnen");
        ButtonWith("Zurück").PerformClick();
        if (reader.SelectedText != "Zielpunkt") return Fail("zurück");
        await Submit("titel:Modellbericht");
        if (!reader.Text.Contains("Erster Beitrag") || ButtonWith("Weiter").Visible) return Fail("Titeltreffer");
        await Submit("Unauffindbar");
        if (reader.Text.Length != 0 || ButtonWith("Weiter").Visible) return Fail("leere Ergebnisliste");
        ButtonWith("Beleg prüfen").PerformClick();
        await main.CitationCompletion.WaitAsync(TimeSpan.FromSeconds(15));
        if (!reader.Text.Contains("Erster Zielpunkt")) return Fail("Zwischenablage prüfen");
        await Submit("Unauffindbar");
        ButtonWith("Belegdatei prüfen").PerformClick();
        await main.CitationCompletion.WaitAsync(TimeSpan.FromSeconds(15));
        return reader.Text.Contains("Erster Zielpunkt") && !reader.Text.Contains("Zweiter ZIELPUNKT") &&
            Descendants(main).OfType<Label>().Any(l => l.Text.Contains("Belegtext und SHA-256 stimmen überein")) || Fail("Beleg erneut öffnen");
    }
}
