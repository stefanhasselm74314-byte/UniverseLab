namespace UniverseLab.ChatArchiv.Win11;

internal sealed class AtlasWindow : Form
{
    internal (AtlasChat Chat, AtlasPassage Passage)? Source { get; private set; }
    private sealed record Topic(string? Value, int Count)
    {
        public override string ToString() => $"{Value ?? "Alle Themen"} ({Count})";
    }

    internal AtlasWindow(List<AtlasChat> rows, int skipped)
    {
        Text = "Projektübersicht";
        MinimumSize = new Size(690, 480);
        Size = new Size(1040, 680);
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Segoe UI", 10);
        var filter = new ComboBox { Name="Themen", Dock=DockStyle.Top, DropDownStyle=ComboBoxStyle.DropDownList };
        var chats = new ListBox { Name="Chats", Dock=DockStyle.Fill, HorizontalScrollbar=true };
        var passages = new ListBox { Name="Passagen", Dock=DockStyle.Fill, HorizontalScrollbar=true };
        var tags = new Label { Dock=DockStyle.Fill, TextAlign=ContentAlignment.MiddleLeft, AutoEllipsis=true };
        var excerpt = new RichTextBox { Dock=DockStyle.Fill, ReadOnly=true, DetectUrls=false };
        var open = new Button { Name="Original", Text="Originalbeitrag öffnen", Dock=DockStyle.Fill, Enabled=false };
        var footer = new Label { Dock=DockStyle.Bottom, Height=32, TextAlign=ContentAlignment.MiddleLeft,
            Text=$"{rows.Count} aktive Chats ausgewertet · {skipped} nicht lesbar" };
        var split = new SplitContainer { Dock=DockStyle.Fill, Size=new Size(1000,600), SplitterDistance=320 };
        var detail = new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=1, RowCount=4, Padding=new Padding(8) };
        detail.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        detail.RowStyles.Add(new RowStyle(SizeType.Absolute,48));
        detail.RowStyles.Add(new RowStyle(SizeType.Percent,40));
        detail.RowStyles.Add(new RowStyle(SizeType.Percent,60));
        detail.RowStyles.Add(new RowStyle(SizeType.Absolute,44));
        detail.Controls.Add(tags,0,0); detail.Controls.Add(passages,0,1);
        detail.Controls.Add(excerpt,0,2); detail.Controls.Add(open,0,3);
        split.Panel1.Controls.Add(chats); split.Panel2.Controls.Add(detail);
        Controls.Add(split); Controls.Add(filter); Controls.Add(footer);

        void SelectSource()
        {
            if (chats.SelectedItem is AtlasChat chat && passages.SelectedItem is AtlasPassage quote)
            { Source = (chat, quote); DialogResult = DialogResult.OK; }
        }
        open.Click += (_,_) => SelectSource();
        passages.DoubleClick += (_,_) => SelectSource();
        passages.SelectedIndexChanged += (_,_) => {
            var quote = passages.SelectedItem as AtlasPassage;
            excerpt.Text = quote?.Text ?? "";
            open.Enabled = quote != null;
        };
        chats.SelectedIndexChanged += (_,_) => {
            passages.Items.Clear();
            excerpt.Clear();
            open.Enabled = false;
            if (chats.SelectedItem is not AtlasChat chat) { tags.Text = ""; return; }
            tags.Text = (chat.Manual ? "Eigene Android-Themen · " : "Automatische Themen · ") + string.Join(" · ", chat.Topics);
            passages.Items.AddRange(chat.Passages);
            if (passages.Items.Count > 0) passages.SelectedIndex = 0;
            else excerpt.Text = "Keine sichtbare Textpassage.";
        };
        filter.SelectedIndexChanged += (_,_) => {
            if (filter.SelectedItem is not Topic topic) return;
            chats.BeginUpdate();
            chats.Items.Clear();
            chats.Items.AddRange(rows.Where(r => topic.Value == null || r.Topics.Contains(topic.Value)).ToArray());
            chats.EndUpdate();
            if (chats.Items.Count > 0) chats.SelectedIndex = 0;
            else { tags.Text = "Keine aktiven Chats."; passages.Items.Clear(); excerpt.Clear(); open.Enabled=false; }
        };
        filter.Items.Add(new Topic(null,rows.Count));
        foreach (var group in rows.SelectMany(r => r.Topics.Distinct()).GroupBy(x => x)
                     .OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase))
            filter.Items.Add(new Topic(group.Key,group.Count()));
        filter.SelectedIndex = 0;
    }
}
