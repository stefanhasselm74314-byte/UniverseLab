namespace UniverseLab.ChatArchiv.Win11;

internal sealed record ChatChange(ArchiveEntry? Before, ArchiveEntry? After, string Description)
{
    internal string Status => Before == null ? "Hinzugekommen" : After == null ? "Fehlt" : "Geändert";

    internal static string? Category(ArchiveEntry? chat) => chat?.Category switch {
        "projekt" => "UniverseLab", "andere" => "Weitere Chats", "papierkorb" => "Papierkorb",
        "loeschung-ausstehend" => "Löschung ausstehend", _ => chat?.Category
    };
}

internal sealed record BackupComparison(List<ChatChange> Changes, int Added, int Missing, int Changed, int Unchanged)
{
    internal Task SaveCsvAsync(string destination, string baselinePath, string currentPath)
    {
        string path = Path.GetFullPath(destination);
        if (!string.Equals(Path.GetExtension(path),".csv",StringComparison.OrdinalIgnoreCase) ||
            new[]{baselinePath,currentPath}.Any(p=>StringComparer.OrdinalIgnoreCase.Equals(Path.GetFullPath(p),path)))
            throw new IOException("Bitte wähle für den Vergleich eine eigene CSV-Datei.");
        var csv = new ExcelCsv();
        string oldFile = Path.GetFileName(baselinePath), newFile = Path.GetFileName(currentPath);
        csv.Row("Ausgangssicherung", "Geöffnete Sicherung", "Status", "Änderung", "Chat-ID",
            "Titel vorher", "Titel jetzt", "Kategorie vorher", "Kategorie jetzt", "SHA-256 vorher", "SHA-256 jetzt");
        foreach (var row in Changes)
            csv.Row(oldFile,newFile,row.Status,row.Description,(row.After ?? row.Before)!.Id,
                row.Before?.Title,row.After?.Title,ChatChange.Category(row.Before),ChatChange.Category(row.After),
                row.Before?.Digest,row.After?.Digest);
        if (Changes.Count == 0)
            csv.Row(oldFile,newFile,"Keine Unterschiede",$"{Unchanged} unveränderte Chats","","","","","","","");
        return csv.SaveAsync(path);
    }

    internal static BackupComparison Compare(AndroidFullBackup baseline, AndroidFullBackup current, CancellationToken token)
    {
        var previous = baseline.Snapshot().ToDictionary(row => row.Id, StringComparer.Ordinal);
        List<ChatChange> changes = [];
        int added = 0, changed = 0, unchanged = 0;
        foreach (var row in current.Snapshot())
        {
            token.ThrowIfCancellationRequested();
            if (!previous.Remove(row.Id, out var old))
            {
                changes.Add(new(null, row, "Hinzugekommen"));
                added++;
                continue;
            }

            List<string> reasons = [];
            if (old.Category != row.Category)
                reasons.Add(AndroidFullBackup.IsTrash(old) == AndroidFullBackup.IsTrash(row) ? "Zuordnung geändert"
                    : AndroidFullBackup.IsTrash(row) ? "In den Papierkorb verschoben" : "Aus dem Papierkorb zurückgeholt");
            if (old.Title != row.Title) reasons.Add("Archivtitel geändert");
            if (old.Digest != row.Digest) reasons.Add("Gesprächs-JSON geändert");
            if (reasons.Count == 0) unchanged++;
            else
            {
                changes.Add(new(old, row, string.Join(" · ", reasons)));
                changed++;
            }
        }
        foreach (var old in previous.Values)
        {
            token.ThrowIfCancellationRequested();
            changes.Add(new(old, null, "Fehlt im geöffneten Backup"));
        }
        return new(changes, added, previous.Count, changed, unchanged);
    }
}

internal sealed class BackupComparisonWindow : Form
{
    internal Task ExportCompletion { get; private set; } = Task.CompletedTask;

    internal BackupComparisonWindow(AndroidFullBackup baseline, AndroidFullBackup current, BackupComparison report,
        Func<string?>? chooseCsv = null)
    {
        Text = "Chatbestand vergleichen";
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(1080, 620);
        MinimumSize = new Size(680, 400);
        var heading = new Label { Dock=DockStyle.Top, AutoSize=true, Padding=new Padding(8),
            Text=$"Ausgangssicherung: {baseline.FilePath}\nGeöffnete Sicherung: {current.FilePath}\n"
                + $"Hinzugekommen: {report.Added}   ·   Fehlen: {report.Missing}   ·   Geändert: {report.Changed}   ·   Unverändert: {report.Unchanged}" };
        var list = new ListView { Dock=DockStyle.Fill, View=View.Details, FullRowSelect=true,
            MultiSelect=false, HideSelection=false };
        list.Columns.Add("Änderung", 290);
        list.Columns.Add("Gespräch", 340);
        list.Columns.Add("Chat-ID", 290);
        var details = new TextBox { Dock=DockStyle.Bottom, ReadOnly=true, Multiline=true, Height=105,
            ScrollBars=ScrollBars.Vertical };
        string Version(ArchiveEntry? chat) => chat == null ? "Kein Eintrag" : chat.Title + " · " + ChatChange.Category(chat);
        foreach (var change in report.Changes)
        {
            var chat = (change.After ?? change.Before)!;
            list.Items.Add(new ListViewItem(new[]{change.Description,chat.Title,chat.Id}) { Tag=change });
        }
        var compare = new Button { Dock=DockStyle.Bottom, Text="Sichtbare Beiträge vergleichen", Height=40, Enabled=false };
        bool loading = false;
        FormClosing += (_, e) => { if (loading) e.Cancel = true; };
        var export = new Button { Dock=DockStyle.Bottom, Name="BestandCSV", Text="Änderungsliste speichern (CSV)", Height=40 };
        string? PickCsv()
        {
            using var picker = new SaveFileDialog { Filter="CSV-Datei (*.csv)|*.csv", DefaultExt="csv",
                FileName=$"ChatArchiv_Backupvergleich_{DateTime.Now:yyyyMMdd_HHmmss}.csv" };
            return picker.ShowDialog(this)==DialogResult.OK ? picker.FileName : null;
        }
        async Task ExportCsv()
        {
            if (loading) return;
            var path = chooseCsv == null ? PickCsv() : chooseCsv();
            if (path == null) return;
            loading = true;
            Enabled = false;
            UseWaitCursor = true;
            try
            {
                await Task.Run(()=>report.SaveCsvAsync(path,baseline.FilePath,current.FilePath));
                details.Text = "Änderungsliste gespeichert" + Environment.NewLine + path;
            }
            catch (Exception error) { MessageBox.Show(this,error.Message,"CSV-Export fehlgeschlagen"); }
            finally { UseWaitCursor = false; Enabled = true; loading = false; }
        }
        export.Click += async (_,_) => await (ExportCompletion = ExportCsv());
        compare.Click += async (_,_) => {
            if (list.SelectedItems.Count != 1 || list.SelectedItems[0].Tag is not ChatChange row) return;
            loading = true;
            Enabled = false;
            UseWaitCursor = true;
            try
            {
                var diff = await Task.Run(() => MessageComparison.Compare(
                    row.Before == null ? [] : baseline.Messages(row.Before),
                    row.After == null ? [] : current.Messages(row.After)));
                UseWaitCursor = false;
                Enabled = true;
                using var detail = new MessageComparisonWindow(new ComparisonReport(row,baseline.FilePath,current.FilePath,diff));
                detail.ShowDialog(this);
            }
            catch (Exception error) { MessageBox.Show(this,error.Message,"Beitragsvergleich fehlgeschlagen"); }
            finally { UseWaitCursor = false; Enabled = true; loading = false; }
        };
        list.SelectedIndexChanged += (_,_) => {
            compare.Enabled = list.SelectedItems.Count == 1;
            if (list.SelectedItems.Count == 1 && list.SelectedItems[0].Tag is ChatChange change)
                details.Lines = [change.Description, "Vorher: " + Version(change.Before), "Jetzt: " + Version(change.After)];
        };
        Controls.Add(list); Controls.Add(details); Controls.Add(compare); Controls.Add(export); Controls.Add(heading);
        if (list.Items.Count == 0) details.Text = "Die geprüften Gesprächsfassungen, Archivtitel und Zuordnungen stimmen überein.";
        else Shown += (_,_) => list.Items[0].Selected = true;
    }
}
