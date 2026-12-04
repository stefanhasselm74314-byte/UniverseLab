namespace UniverseLab.ChatArchiv.Win11;

internal sealed class CitationBatchWindow : Form
{
    internal SourceContribution.FileResult? SelectedSource { get; private set; }

    internal CitationBatchWindow(IReadOnlyList<SourceContribution.FileResult> results)
    {
        Text = "Belegprüfung";
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(920,550);
        MinimumSize = new Size(580,360);
        var list = new ListView { Name="Belege", Dock=DockStyle.Fill, View=View.Details,
            FullRowSelect=true, MultiSelect=false, HideSelection=false };
        list.Columns.Add("Datei",320);
        list.Columns.Add("Ergebnis",145);
        list.Columns.Add("Beitrag",90);
        var details = new TextBox { Dock=DockStyle.Bottom, ReadOnly=true, Multiline=true, Height=82,
            ScrollBars=ScrollBars.Vertical };
        var open = new Button { Name="Quelle", Dock=DockStyle.Bottom, Text="Originalbeitrag öffnen", Height=40, Enabled=false };
        var summary = new Label { Dock=DockStyle.Top, Height=35, Padding=new Padding(8),
            Text=$"{results.Count} Dateien geprüft · {results.Count(r=>r.Index>=0)} bestätigt · {results.Count(r=>r.Index<0)} ohne bestätigte Quelle" };
        foreach (var row in results)
        {
            var item = new ListViewItem(Path.GetFileName(row.Path)) { Tag=row };
            item.SubItems.Add(row.Index>=0 ? "Bestätigt" : "Unbestätigt");
            item.SubItems.Add(row.Index>=0 ? (row.Index+1).ToString() : "–");
            list.Items.Add(item);
        }
        SourceContribution.FileResult? Selection() => list.SelectedItems.Count==1
            ? list.SelectedItems[0].Tag as SourceContribution.FileResult : null;
        list.SelectedIndexChanged += (_,_) => {
            var row = Selection();
            details.Text = row==null ? "" : row.Path + Environment.NewLine + row.Status;
            open.Enabled = row is { Index: >=0 };
        };
        void OpenSource()
        {
            if (Selection() is not { Index: >=0 } row) return;
            SelectedSource = row;
            DialogResult = DialogResult.OK;
        }
        list.DoubleClick += (_,_) => OpenSource();
        open.Click += (_,_) => OpenSource();
        Controls.Add(list); Controls.Add(details); Controls.Add(open); Controls.Add(summary);
        AcceptButton = open;
        Shown += (_,_) => { if (list.Items.Count>0) list.Items[0].Selected=true; };
    }
}
