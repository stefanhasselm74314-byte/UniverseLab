namespace UniverseLab.ChatArchiv.Win11;

internal sealed record ChangeSection(int BeforeStart, int BeforeCount, int AfterStart, int AfterCount);

internal sealed record MessageComparison(IReadOnlyList<VisibleMessage> Before, IReadOnlyList<VisibleMessage> After,
    int Prefix, int Suffix, IReadOnlyList<ChangeSection> Sections, bool Coarse)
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
        int n = before.Count - prefix - suffix, m = after.Count - prefix - suffix;
        var whole = new ChangeSection(prefix,n,prefix,m);
        if (n == 0 || m == 0)
            return new(before,after,prefix,suffix,n == 0 && m == 0 ? [] : [whole],false);

        // Bound Myers' edit-distance search. Sparse edits can be far apart in a long chat.
        const int maxDistance = 256;
        if (Math.Abs(n - m) <= maxDistance)
        {
            var keys = new Dictionary<(string Role,string Body),int>();
            int[] Encode(IReadOnlyList<VisibleMessage> messages, int count)
            {
                var ids = new int[count];
                for (int i = 0; i < count; i++)
                {
                    var msg = messages[prefix+i];
                    var key = (msg.Role,msg.Body);
                    if (!keys.TryGetValue(key,out int id)) keys.Add(key,id=keys.Count);
                    ids[i] = id;
                }
                return ids;
            }
            var sections = Align(Encode(before,n),Encode(after,m),prefix,maxDistance);
            if (sections != null) return new(before,after,prefix,suffix,sections,false);
        }
        return new(before,after,prefix,suffix,[whole],true);
    }

    private static List<ChangeSection>? Align(int[] a, int[] b, int offset, int budget)
    {
        int center = budget + 1;
        var frontier = new int[2 * budget + 3];
        var history = new List<int[]>();
        for (int depth = 0; depth <= budget; depth++)
        {
            for (int k = -depth; k <= depth; k += 2)
            {
                int i = center + k;
                bool down = k == -depth || (k != depth && frontier[i-1] < frontier[i+1]);
                int x = down ? frontier[i+1] : frontier[i-1]+1;
                int y = x-k;
                while (x < a.Length && y < b.Length && a[x] == b[y]) { x++; y++; }
                frontier[i] = x;
                if (x == a.Length && y == b.Length)
                    return BuildSections(history,a.Length,b.Length,offset,center);
            }
            history.Add((int[])frontier.Clone());
        }
        return null;
    }

    private static List<ChangeSection> BuildSections(List<int[]> history,int n,int m,int offset,int center)
    {
        // Recover each inserted/deleted element, then combine edits with no equal message between them.
        var reversed = new List<ChangeSection>();
        int x = n, y = m;
        for (int depth = history.Count; depth > 0; depth--)
        {
            int k = x-y, i = center+k;
            var previous = history[depth-1];
            bool down = k == -depth || (k != depth && previous[i-1] < previous[i+1]);
            int previousK = down ? k+1 : k-1;
            x = previous[center+previousK];
            y = x-previousK;
            reversed.Add(new(offset+x,down ? 0 : 1,offset+y,down ? 1 : 0));
        }
        reversed.Reverse();
        var result = new List<ChangeSection>();
        foreach (var edit in reversed)
        {
            var last = result.LastOrDefault();
            if (last != null && last.BeforeStart + last.BeforeCount == edit.BeforeStart &&
                last.AfterStart + last.AfterCount == edit.AfterStart)
                result[^1] = last with { BeforeCount=last.BeforeCount+edit.BeforeCount, AfterCount=last.AfterCount+edit.AfterCount };
            else result.Add(edit);
        }
        return result;
    }
}

internal sealed class MessageComparisonWindow : Form
{
    internal MessageComparisonWindow(ComparisonReport report)
    {
        var diff = report.Diff;
        Text = "Sichtbare Beiträge vergleichen · " + report.Entry.Title;
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(1080, 620);
        MinimumSize = new Size(680, 400);
        string summary = (diff.BeforeSpan, diff.AfterSpan) switch {
            (0, 0) => "Reihenfolge, Rollen und Texte der sichtbaren Beiträge stimmen überein.",
            (0, _) => $"Hinzugekommene sichtbare Beiträge: {diff.AfterSpan}",
            (_, 0) => $"Entfallene sichtbare Beiträge: {diff.BeforeSpan}",
            _ when diff.Coarse => "Grobvergleich: Viele Änderungen. Der angezeigte Bereich kann gleiche Beiträge enthalten.",
            _ => $"Änderungsabschnitte: {diff.Sections.Count}"
        };
        var heading = new Label { Text=summary, Dock=DockStyle.Top, AutoSize=true, Padding=new Padding(8) };
        if (diff.BeforeSpan != 0 || diff.AfterSpan != 0)
        {
            var columns = new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=2, RowCount=1 };
            columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
            columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
            columns.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            var sectionPicker = new ComboBox { Name="Abschnitte", Dock=DockStyle.Top,
                DropDownStyle=ComboBoxStyle.DropDownList, AccessibleName="Änderungsabschnitt" };
            string Range(int start,int count) => count switch {
                0 => "–", 1 => (start+1).ToString(), _ => $"{start+1}–{start+count}" };
            for (int i = 0; i < diff.Sections.Count; i++)
            {
                var part = diff.Sections[i];
                sectionPicker.Items.Add($"{i+1} von {diff.Sections.Count} · Vorher {Range(part.BeforeStart,part.BeforeCount)} · Jetzt {Range(part.AfterStart,part.AfterCount)}");
            }
            sectionPicker.SelectedIndexChanged += (_,_) => {
                if (sectionPicker.SelectedIndex < 0) return;
                var part = diff.Sections[sectionPicker.SelectedIndex];
                columns.SuspendLayout();
                try
                {
                    while (columns.Controls.Count > 0) columns.Controls[0].Dispose();
                    columns.Controls.Add(Pane("Vorher",diff.Before,part.BeforeStart,part.BeforeCount),0,0);
                    columns.Controls.Add(Pane("Jetzt",diff.After,part.AfterStart,part.AfterCount),1,0);
                }
                finally { columns.ResumeLayout(); }
            };
            sectionPicker.SelectedIndex = 0;
            Controls.Add(columns);
            if (diff.Sections.Count > 1) Controls.Add(sectionPicker);
            else sectionPicker.Dispose();
        }
        else { MinimumSize = new Size(620,160); Size = new Size(740,180); }
        Controls.Add(heading);
        var save = new Button { Dock=DockStyle.Bottom, Name="BerichtSpeichern", Text="Vergleichsbericht speichern (HTML)", Height=40 };
        bool saving = false;
        FormClosing += (_, e) => { if (saving) e.Cancel=true; };
        save.Click += async (_,_) => {
            using var picker = new SaveFileDialog { Filter="HTML-Bericht (*.html)|*.html", DefaultExt="html",
                FileName=$"ChatArchiv_Vergleich_{DateTime.Now:yyyyMMdd_HHmmss}.html" };
            if (picker.ShowDialog(this) != DialogResult.OK) return;
            saving = true;
            save.Enabled = false;
            try
            {
                await Task.Run(()=>report.Save(picker.FileName));
                save.Text = "Bericht gespeichert · erneut speichern (HTML)";
            }
            catch (Exception error) { MessageBox.Show(this,error.Message,"Bericht konnte nicht gespeichert werden"); }
            finally { saving=false; save.Enabled=true; }
        };
        Controls.Add(save);
        // Dock the button before the fill panel so the reader ends above it.
        save.SendToBack();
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
