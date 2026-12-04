namespace UniverseLab.ChatArchiv.Win11;

internal sealed class CitationBatchWindow : Form
{
    internal SourceContribution.FileResult? SelectedSource { get; private set; }

    internal CitationBatchWindow(IReadOnlyList<SourceContribution.FileResult> results,
        DateTimeOffset checkedAt, string archive)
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
        var filter = new CheckBox { Name="NurUnbestaetigte", Text="Nur unbestätigte Belege",
            Dock=DockStyle.Top, AutoSize=true, Padding=new Padding(8,2,8,2) };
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
        var save = new Button { Name="Bericht", Dock=DockStyle.Bottom, Text="Prüfbericht speichern (CSV)", Height=40 };
        void RefreshRows()
        {
            var previous = Selection();
            ListViewItem? selectedItem = null;
            list.BeginUpdate();
            try
            {
                list.Items.Clear();
                foreach (var row in CitationReport.VisibleRows(results, filter.Checked))
                {
                    var item = new ListViewItem(Path.GetFileName(row.Path)) { Tag=row };
                    item.SubItems.Add(row.Index>=0 ? "Bestätigt" : "Unbestätigt");
                    item.SubItems.Add(row.Index>=0 ? (row.Index+1).ToString() : "–");
                    list.Items.Add(item);
                    if (ReferenceEquals(row, previous)) selectedItem = item;
                }
            }
            finally { list.EndUpdate(); }
            save.Text = filter.Checked ? "Unbestätigte Belege als CSV speichern" : "Prüfbericht speichern (CSV)";
            save.Enabled = list.Items.Count > 0;
            if (list.Items.Count == 0)
            {
                details.Text = "Keine unbestätigten Belege.";
                open.Enabled = false;
                return;
            }
            selectedItem ??= list.Items[0];
            selectedItem.Selected = true;
            selectedItem.Focused = true;
            selectedItem.EnsureVisible();
        }
        filter.CheckedChanged += (_,_) => RefreshRows();
        bool saving = false;
        FormClosing += (_, e) => { if (saving) e.Cancel = true; };
        save.Click += async (_, _) => {
            using var picker = new SaveFileDialog { Filter="CSV-Datei (*.csv)|*.csv", DefaultExt="csv",
                FileName=$"ChatArchiv_Belegpruefung{(filter.Checked ? "_Unbestaetigt" : "")}_{checkedAt:yyyyMMdd_HHmmss}.csv" };
            if (picker.ShowDialog(this) != DialogResult.OK) return;
            saving = true;
            Enabled = false;
            try
            {
                await CitationReport.SaveAsync(picker.FileName, results, checkedAt, archive, filter.Checked);
                details.Text = "Prüfbericht gespeichert" + Environment.NewLine + picker.FileName;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
            {
                MessageBox.Show(this, error.Message, "Speichern fehlgeschlagen", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally { saving = false; Enabled = true; }
        };
        Controls.Add(list); Controls.Add(details); Controls.Add(open); Controls.Add(save); Controls.Add(filter); Controls.Add(summary);
        AcceptButton = open;
        Shown += (_,_) => RefreshRows();
    }
}
