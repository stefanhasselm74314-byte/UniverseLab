namespace UniverseLab.ChatArchiv.Win11;

internal sealed record ChatChange(ArchiveEntry? Before, ArchiveEntry? After, string Description);

internal sealed record BackupComparison(List<ChatChange> Changes, int Added, int Missing, int Changed, int Unchanged)
{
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
    internal BackupComparisonWindow(AndroidFullBackup baseline, AndroidFullBackup current, BackupComparison report)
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
        string Version(ArchiveEntry? chat) => chat == null ? "Kein Eintrag" : chat.Title + " · " + (chat.Category switch {
            "projekt" => "UniverseLab", "andere" => "Weitere Chats", "papierkorb" => "Papierkorb",
            "loeschung-ausstehend" => "Löschung ausstehend", _ => chat.Category });
        foreach (var change in report.Changes)
        {
            var chat = (change.After ?? change.Before)!;
            list.Items.Add(new ListViewItem(new[]{change.Description,chat.Title,chat.Id}) { Tag=change });
        }
        var compare = new Button { Dock=DockStyle.Bottom, Text="Sichtbare Beiträge vergleichen", Height=40, Enabled=false };
        bool loading = false;
        FormClosing += (_, e) => { if (loading) e.Cancel = true; };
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
        Controls.Add(list); Controls.Add(details); Controls.Add(compare); Controls.Add(heading);
        if (list.Items.Count == 0) details.Text = "Die geprüften Gesprächsfassungen, Archivtitel und Zuordnungen stimmen überein.";
        else Shown += (_,_) => list.Items[0].Selected = true;
    }
}
