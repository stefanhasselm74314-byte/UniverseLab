namespace UniverseLab.ChatArchiv.Win11;

internal sealed record MessageComparison(IReadOnlyList<VisibleMessage> Before, IReadOnlyList<VisibleMessage> After,
    int Prefix, int Suffix)
{
    internal int BeforeSpan => Before.Count - Prefix - Suffix;
    internal int AfterSpan => After.Count - Prefix - Suffix;

    internal static MessageComparison Compare(IReadOnlyList<VisibleMessage> before, IReadOnlyList<VisibleMessage> after)
    {
        static bool Same(VisibleMessage a, VisibleMessage b) => a.Role == b.Role && a.Body == b.Body;
        int limit = Math.Min(before.Count, after.Count);
        int prefix = 0, suffix = 0;
        while (prefix < limit && Same(before[prefix], after[prefix])) prefix++;
        while (suffix < limit - prefix && Same(before[^(suffix + 1)], after[^(suffix + 1)])) suffix++;
        return new(before, after, prefix, suffix);
    }
}

internal sealed class MessageComparisonWindow : Form
{
    internal MessageComparisonWindow(string title, MessageComparison diff)
    {
        Text = "Sichtbare Beiträge vergleichen · " + title;
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(1080, 620);
        MinimumSize = new Size(680, 400);
        string summary = (diff.BeforeSpan, diff.AfterSpan) switch {
            (0, 0) => "Reihenfolge, Rollen und Texte der sichtbaren Beiträge stimmen überein.",
            (0, _) => $"Hinzugekommene sichtbare Beiträge: {diff.AfterSpan}",
            (_, 0) => $"Entfallene sichtbare Beiträge: {diff.BeforeSpan}",
            _ => $"Abweichender Abschnitt · vorher {diff.BeforeSpan} Beiträge · jetzt {diff.AfterSpan} Beiträge"
        };
        var heading = new Label { Text=summary, Dock=DockStyle.Top, AutoSize=true, Padding=new Padding(8) };
        if (diff.BeforeSpan != 0 || diff.AfterSpan != 0)
        {
            var columns = new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=2, RowCount=1 };
            columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
            columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
            columns.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            columns.Controls.Add(Pane("Vorher",diff.Before,diff.Prefix,diff.BeforeSpan),0,0);
            columns.Controls.Add(Pane("Jetzt",diff.After,diff.Prefix,diff.AfterSpan),1,0);
            Controls.Add(columns);
        }
        else { MinimumSize = new Size(620,160); Size = new Size(740,180); }
        Controls.Add(heading);
    }

    private static Panel Pane(string label, IReadOnlyList<VisibleMessage> messages, int start, int count)
    {
        var panel = new Panel { Dock=DockStyle.Fill, Padding=new Padding(6) };
        var heading = new Label { Dock=DockStyle.Top, Text=$"{label} · {messages.Count} sichtbare Beiträge", AutoSize=true };
        var reader = new RichTextBox { Name=label+"Text", Dock=DockStyle.Fill, ReadOnly=true, DetectUrls=false };
        panel.Controls.Add(reader);
        if (count > 0)
        {
            var selector = new ComboBox { Name=label+"Auswahl", Dock=DockStyle.Top, DropDownStyle=ComboBoxStyle.DropDownList };
            selector.BeginUpdate();
            for (int i = start; i < start + count; i++)
                selector.Items.Add($"Beitrag {i + 1} · {SourceContribution.Role(messages[i])}");
            selector.EndUpdate();
            selector.SelectedIndexChanged += (_,_) => {
                if (selector.SelectedIndex >= 0) reader.Text = messages[start + selector.SelectedIndex].Body;
            };
            selector.SelectedIndex = 0;
            panel.Controls.Add(selector);
        }
        else reader.Text = "Kein Beitrag an dieser Stelle.";
        panel.Controls.Add(heading);
        return panel;
    }
}
