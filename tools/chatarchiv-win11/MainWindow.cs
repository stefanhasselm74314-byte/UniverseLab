using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace UniverseLab.ChatArchiv.Win11;

public sealed class MainWindow : Form
{
    private static readonly Color Background = Color.FromArgb(8, 17, 28);
    private static readonly Color Panel = Color.FromArgb(21, 34, 48);
    private static readonly Color Accent = Color.FromArgb(116, 188, 244);
    private static readonly Color Foreground = Color.FromArgb(230, 239, 248);
    private static readonly Color Muted = Color.FromArgb(157, 180, 204);

    private readonly IArchiveReader _store;
    private CancellationTokenSource _closing = new();
    private readonly ListBox _list = new();
    private readonly RichTextBox _reader = new();
    private readonly TextBox _query = new();
    private readonly ComboBox _category = new();
    private readonly Label _status = new();
    private readonly Label _heading = new();
    private readonly Label _subheading = new();
    private readonly List<Button> _busyButtons = [];
    private List<ArchiveEntry>? _searchResults;
    private List<VisibleMessage> _currentMessages = [];
    private ArchiveEntry? _current;
    private bool _busy;
    private string? _recentBackupPath;
    private readonly Button? _recentBackupButton;
    internal Task BackupOpenCompletion { get; private set; } = Task.CompletedTask;
    internal Task SearchCompletion { get; private set; } = Task.CompletedTask;
    private string _submittedQuery = "";
    private List<ArchiveSearch.Passage> _passages = [];
    private int _passageIndex;
    private bool _wholeChat;
    private readonly FlowLayoutPanel _navigation = new();
    private readonly Button _previous;
    private readonly Button _next;
    private readonly Button _toggleView;
    private readonly Button _context;
    private readonly Button _cite;
    private readonly Button _saveCitation;
    private readonly Func<string?,string[]> _pickCitationPath;
    private readonly Action<string> _copyCitation;
    private readonly Func<string> _readCitation;
    internal Task CitationCompletion { get; private set; } = Task.CompletedTask;
    private bool _showContext;
    private bool _linkedSource;

    private sealed record ChatRow(ArchiveEntry Entry)
    {
        public override string ToString() => $"{Entry.Date}   {Entry.Title}";
    }

    public MainWindow() : this(new ArchiveStore()) { }

    internal MainWindow(IArchiveReader store, Action<string>? copyCitation = null, Func<string>? readCitation = null,
        Func<string?,string[]>? pickCitationPath = null)
    {
        _store = store;
        _copyCitation = copyCitation ?? Clipboard.SetText;
        _readCitation = readCitation ?? Clipboard.GetText;
        _pickCitationPath = pickCitationPath ?? PickCitationPath;
        bool backupView = store is AndroidFullBackup;
        FormClosing += (_, e) => { if (_busy) { _closing.Cancel(); e.Cancel = true; SetStatus("Vorgang wird beendet …"); } };
        FormClosed += (_, _) => _closing.Dispose();
        Text = "UniverseLab ChatArchiv – Windows x64 (0.14.0)";
        if (backupView) Text += " · Android-Vollbackup";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(850, 580);
        Size = new Size(1280, 820);
        BackColor = Background;
        ForeColor = Foreground;
        Font = new Font("Segoe UI", 10f);

        var title = new Label
        {
            Text = backupView ? "ChatArchiv  ·  Android-Vollbackup" : "UniverseLab  ·  ChatArchiv für Windows",
            Font = new Font("Segoe UI Semibold", 18), ForeColor = Foreground,
            Dock = DockStyle.Top, Height = 48, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(15, 0, 0, 0)
        };


        var toolbar = new FlowLayoutPanel
        {
            Name = "Werkzeugleiste", Dock = DockStyle.Top, FlowDirection = FlowDirection.LeftToRight,
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Padding = new Padding(10, 3, 6, 3)
        };
        if (store is AndroidFullBackup snapshot)
        {
            toolbar.Controls.Add(CreateButton($"Forschungsregister ({snapshot.Register.Count})", (_, _) => ShowRegister(snapshot)));
            toolbar.Controls.Add(CreateButton("Mit älterem Backup vergleichen", async (_, _) => await CompareBackup(snapshot)));
        }
        else if (store is ArchiveStore local)
        {
            _recentBackupPath = local.ReadRecentBackup();
            toolbar.Controls.Add(CreateButton("Android-Vollbackup öffnen", async (_, _) =>
                await (BackupOpenCompletion = OpenFullBackup())));
            _recentBackupButton = CreateButton("Letztes Vollbackup öffnen", async (_, _) =>
                await (BackupOpenCompletion = OpenFullBackup(_recentBackupPath)));
            _recentBackupButton.Visible = _recentBackupPath != null;
            toolbar.Controls.Add(_recentBackupButton);
        }
        if (!backupView) toolbar.Controls.Add(CreateButton("JSON / ZIP importieren", async (_, _) => await ImportFiles()));
        if (!backupView) toolbar.Controls.Add(CreateButton("Ordner durchsuchen", async (_, _) => await ImportFolder()));
        toolbar.Controls.Add(CreateButton("Projektübersicht", async (_, _) => await OpenAtlas()));
        toolbar.Controls.Add(CreateButton("Beleg prüfen", async (_,_) => await (CitationCompletion = OpenCitation())));
        toolbar.Controls.Add(CreateButton("Belegdatei prüfen", async (_,_) => {
            var paths = _pickCitationPath(null);
            if (paths.Length != 0) await (CitationCompletion = paths.Length == 1 ? OpenCitation(paths[0]) : OpenCitations(paths));
        }));
        toolbar.Controls.Add(CreateButton("Volltext suchen", async (_, _) => await (SearchCompletion = Search())));
        toolbar.Controls.Add(CreateButton("Forschungsnavigator", async (_, _) => await OpenNavigator()));
        toolbar.Controls.Add(CreateButton("Chat exportieren", (_, _) => ExportSelected()));
        if (!backupView) toolbar.Controls.Add(CreateButton("Archiv als ZIP sichern", async (_, _) => await Backup()));


        var footer = new Panel { Dock = DockStyle.Bottom, Height = 35, BackColor = Panel };
        _status.Dock = DockStyle.Fill;
        _status.ForeColor = Accent;
        _status.TextAlign = ContentAlignment.MiddleLeft;
        _status.Padding = new Padding(12, 0, 0, 0);
        footer.Controls.Add(_status);

        var split = new SplitContainer
        {
            Dock = DockStyle.Fill, Orientation = Orientation.Vertical, SplitterWidth = 7,
            Size = new Size(1080, 600), SplitterDistance = 390, BackColor = Background, Panel1MinSize = 280, Panel2MinSize = 400
        };

        var leftTop = new TableLayoutPanel { Dock = DockStyle.Top, Height = 108, ColumnCount = 1, Padding = new Padding(8) };
        leftTop.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        leftTop.RowStyles.Add(new RowStyle(SizeType.Absolute, 45));
        _query.Dock = DockStyle.Fill;
        _query.BackColor = Panel;
        _query.ForeColor = Foreground;
        _query.BorderStyle = BorderStyle.FixedSingle;
        _query.PlaceholderText = "Wörter ODER · „Wortfolge“ · titel:Begriff";
        _query.KeyDown += async (_, args) =>
        {
            if (args.KeyCode == Keys.Enter) { args.SuppressKeyPress = true; await (SearchCompletion = Search()); }
        };
        leftTop.Controls.Add(_query, 0, 0);

        _category.Name = "Chatkategorie";
        _category.Dock = DockStyle.Fill;
        _category.DropDownStyle = ComboBoxStyle.DropDownList;
        _category.FlatStyle = FlatStyle.Flat;
        _category.BackColor = Panel;
        _category.ForeColor = Foreground;
        _category.Items.AddRange(["Alle Chats", "UniverseLab", "Weitere Chats"]);
        if (backupView) _category.Items.Add("Papierkorb");
        _category.SelectedIndex = 0;
        _category.SelectedIndexChanged += (_, _) => PopulateList();
        leftTop.Controls.Add(_category, 0, 1);

        var leftBottom = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, Height = 50, Padding = new Padding(5), WrapContents = false
        };
        leftBottom.Controls.Add(CreateButton("→ UniverseLab", (_, _) => ChangeCategory("projekt")));
        leftBottom.Controls.Add(CreateButton("→ Weitere", (_, _) => ChangeCategory("andere")));
        _list.Name = "Gespräche";
        _list.Dock = DockStyle.Fill;
        _list.BackColor = Panel;
        _list.ForeColor = Foreground;
        _list.BorderStyle = BorderStyle.None;
        _list.IntegralHeight = false;
        _list.HorizontalScrollbar = true;
        _list.ItemHeight = 27;
        _list.SelectedIndexChanged += (_, _) => ShowSelected();
        split.Panel1.Controls.Add(_list);
        split.Panel1.Controls.Add(leftTop);
        if (!backupView) split.Panel1.Controls.Add(leftBottom);

        var info = new Panel { Dock = DockStyle.Top, Height = 87, Padding = new Padding(14, 5, 5, 5) };
        _heading.Text = "Gespräch auswählen";
        _heading.Font = new Font("Segoe UI Semibold", 15f);
        _heading.ForeColor = Accent;
        _heading.Dock = DockStyle.Top;
        _heading.Height = 44;
        _subheading.Text = "Originaler sichtbarer Gesprächspfad · keine Cloudverbindung";
        _subheading.ForeColor = Muted;
        _subheading.Dock = DockStyle.Top;
        _subheading.Height = 32;
        info.Controls.Add(_subheading);
        info.Controls.Add(_heading);

        var readerBottom = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, Height = 47, Padding = new Padding(8, 2, 0, 0), WrapContents = false
        };
        readerBottom.Controls.Add(CreateButton("Gespräch kopieren", (_, _) => CopyChat()));
        readerBottom.Controls.Add(CreateButton("JSON-Original exportieren", (_, _) => ExportSelected(forceJson: true)));
        if (store is AndroidFullBackup archive)
            readerBottom.Controls.Add(CreateButton("Altversionen", (_, _) => ShowVersions(archive)));
        readerBottom.AutoScroll = true;
        _navigation.Dock = DockStyle.Top;
        _navigation.AutoSize = true;
        _navigation.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        _navigation.WrapContents = true;
        _navigation.Visible = false;
        _previous = CreateButton("Zurück", (_,_) => ShowPassage(_passageIndex - 1), managedByBusy: false);
        _next = CreateButton("Weiter", (_,_) => ShowPassage(_passageIndex + 1), managedByBusy: false);
        _toggleView = CreateButton("Ganzer Chat", (_,_) => {
            if (_wholeChat) ShowPassage(_passageIndex);
            else { ShowWholeChat(); UpdateNavigation(); }
        }, managedByBusy: false);
        _context = CreateButton("Kontext zeigen", (_,_) => {
            _showContext = !_showContext;
            ShowPassage(_passageIndex);
        }, managedByBusy: false);
        _cite = CreateButton("Beleg kopieren", (_,_) => CopySource(), managedByBusy: false);
        _saveCitation = CreateButton("Beleg speichern", async (_,_) => await (CitationCompletion = SaveCitation()), managedByBusy: false);
        _navigation.Controls.AddRange([_previous,_next,_context,_cite,_saveCitation,_toggleView]);
        _reader.Name = "Originaltext";
        _reader.HideSelection = false;
        _reader.Dock = DockStyle.Fill;
        _reader.ReadOnly = true;
        _reader.BorderStyle = BorderStyle.None;
        _reader.BackColor = Panel;
        _reader.ForeColor = Foreground;
        _reader.Font = new Font("Segoe UI", 11f);
        _reader.ScrollBars = RichTextBoxScrollBars.Vertical;
        _reader.WordWrap = true;
        _reader.DetectUrls = false;
        split.Panel2.Controls.Add(_reader);
        split.Panel2.Controls.Add(_navigation);
        split.Panel2.Controls.Add(info);
        split.Panel2.Controls.Add(readerBottom);

        Controls.Add(split);
        if (store is AndroidFullBackup full)
        {
            var inventory = new Label
            {
                Name = "Sicherungsbestand", Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(14, 4, 8, 6),
                ForeColor = Foreground, BackColor = Panel,
                Text = $"Gesamtbestand · {full.ActiveCount} aktive Chats · {full.ProjectCount} UniverseLab · {full.OtherCount} weitere Chats"
                    + Environment.NewLine + $"Papierkorb: {full.TrashCount} · Altversionen: {full.Versions} · Registereinträge: {full.Register.Count}"
            };
            Controls.Add(inventory);
        }
        Controls.Add(toolbar);
        Controls.Add(title);
        Controls.Add(footer);
        SetStatus($"Lokal gespeichert: {_store.Count} Chats. Keine Anmeldung und keine Datenübertragung.");
        PopulateList();
    }

    private Button CreateButton(string text, EventHandler handler, bool managedByBusy = true)
    {
        var button = new Button
        {
            Text = text, Height = 39, AutoSize = true, Margin = new Padding(4),
            Padding = new Padding(11, 2, 11, 2), FlatStyle = FlatStyle.Flat,
            BackColor = Panel, ForeColor = Accent, Cursor = Cursors.Hand
        };
        button.FlatAppearance.BorderColor = Accent;
        button.FlatAppearance.BorderSize = 1;
        button.Click += handler;
        if (managedByBusy) _busyButtons.Add(button);
        return button;
    }

    private void SetStatus(string value) => _status.Text = value;

    private void PopulateList()
    {
        string? previousId = (_list.SelectedItem as ChatRow)?.Entry.Id;
        var entries = (_searchResults ?? _store.Snapshot()).Where(entry => _category.SelectedIndex switch
        {
            1 => entry.Category == "projekt", 2 => entry.Category == "andere", 3 => AndroidFullBackup.IsTrash(entry), _ => !AndroidFullBackup.IsTrash(entry)
        }).ToList();
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var entry in entries) _list.Items.Add(new ChatRow(entry));
        _list.EndUpdate();
        if (previousId != null)
            for (int i = 0; i < _list.Items.Count; i++)
                if ((_list.Items[i] as ChatRow)?.Entry.Id == previousId) { _list.SelectedIndex = i; break; }
        if (_searchResults != null && _list.Items.Count > 0 && _list.SelectedIndex < 0) _list.SelectedIndex = 0;
        if (_list.SelectedIndex < 0) ShowSelected();
        SetStatus(_store is AndroidFullBackup backup
            ? $"{entries.Count} Chats angezeigt · {_store.Count} einschließlich Papierkorb · {backup.Versions} Altversionen im Vollbackup"
            : $"{entries.Count} Chats angezeigt · {_store.Count} lokal gespeichert");
    }

    private void ShowSelected()
    {
        _passages = [];
        _passageIndex = 0;
        _linkedSource = false;
        _showContext = false;
        _navigation.Visible = false;
        _reader.Clear();
        if (_list.SelectedItem is not ChatRow row)
        {
            _current = null;
            _currentMessages = [];
            bool empty = _store.Count == 0 && _store is ArchiveStore;
            _heading.Text = empty ? "Dein lokales Archiv ist leer" : "Gespräch auswählen";
            _subheading.Text = empty ? "Handy-Sicherung: Android-Vollbackup öffnen" : "";
            if (empty) _reader.Text = "Für einen ChatGPT-Export wähle oben „JSON / ZIP importieren“.";
            return;
        }
        _current = row.Entry;
        _currentMessages = [];
        try
        {
            _currentMessages = _store.Messages(row.Entry);
            _heading.Text = row.Entry.Title;
            if (_searchResults != null)
            {
                var locations = ArchiveSearch.Locate(_submittedQuery,row.Entry.Title,_currentMessages);
                _passages = locations.Passages;
                if (_passages.Count > 0)
                {
                    _navigation.Visible = true;
                    ShowPassage(0);
                    return;
                }
                ShowWholeChat();
                _subheading.Text = locations.Title ? "Treffer im Titel · ganzer Chat" : "Im aktuellen Gesprächspfad wurde keine passende Textstelle gefunden.";
                return;
            }
            ShowWholeChat();
        }
        catch (Exception exception) { ShowError("Gespräch nicht lesbar", exception); }
    }

    private void ShowWholeChat()
    {
        if (_current == null) return;
        _wholeChat = true;
        _subheading.Text = $"{_current.Date}  ·  {_currentMessages.Count} sichtbare Beiträge  ·  {_current.Id}";
        var contents = ArchiveStore.Markdown(_current,_currentMessages);
        if (contents.Length > 2_000_000)
            contents = contents[..2_000_000] + "\n\n[Anzeige auf 2 Mio. Zeichen begrenzt. Export enthält alle Beiträge.]";
        _reader.Text = contents;
        _reader.Select(0,0);
        _reader.ScrollToCaret();
    }

    private void ShowPassage(int index)
    {
        if (index < 0 || index >= _passages.Count) return;
        _wholeChat = false;
        _passageIndex = index;
        var hit = _passages[index];
        var message = _currentMessages[hit.Index];
        string label = _linkedSource ? "Quellbeitrag" : $"Fundstelle {index + 1}/{_passages.Count}";
        _subheading.Text = $"{label} · Beitrag {hit.Index + 1}/{_currentMessages.Count} · {SourceContribution.Role(message)}";
        var view = SourceContribution.Render(_currentMessages,hit,_showContext);
        _reader.Text = view.Text;
        _reader.Select(view.Start,view.Length);
        _reader.ScrollToCaret();
        UpdateNavigation();
    }

    private void CopySource()
    {
        if (_current == null || _wholeChat || _passages.Count == 0) return;
        int n = _passages[_passageIndex].Index;
        try
        {
            _copyCitation(SourceContribution.Citation(_current,_currentMessages[n],n,_currentMessages.Count));
            SetStatus($"Beitrag {n + 1} mit Quellenangabe kopiert.");
        }
        catch (System.Runtime.InteropServices.ExternalException error) { ShowError("Zwischenablage nicht verfügbar",error); }
    }

    private string[] PickCitationPath(string? suggested)
    {
        using FileDialog dialog = suggested == null
            ? new OpenFileDialog { Title="ChatArchiv-Belegdatei prüfen",CheckFileExists=true,Multiselect=true }
            : new SaveFileDialog { Title="ChatArchiv-Beleg speichern",FileName=suggested,OverwritePrompt=true };
        dialog.Filter = "ChatArchiv-Beleg (*.txt)|*.txt";
        dialog.DefaultExt = "txt";
        return dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileNames : [];
    }

    private async Task SaveCitation()
    {
        if (_busy || _current == null || _wholeChat || _passages.Count == 0) return;
        int n = _passages[_passageIndex].Index;
        string? path = _pickCitationPath($"Beleg_{SafeName(_current.Title)}_{n+1:D4}.txt").FirstOrDefault();
        if (path == null) return;
        var chat = _current;
        var message = _currentMessages[n];
        int count = _currentMessages.Count;
        MarkBusy(true);
        try
        {
            await Task.Run(() => SourceContribution.SaveAsync(path,
                SourceContribution.Citation(chat,message,n,count),_closing.Token));
            SetStatus($"Beleg für Beitrag {n+1} gespeichert · {Path.GetFileName(path)}");
        }
        catch (OperationCanceledException) { SetStatus("Speichern abgebrochen."); }
        catch (Exception error) { ShowError("Beleg konnte nicht gespeichert werden",error); }
        finally { MarkBusy(false); }
    }

    private async Task OpenCitation(string? path = null)
    {
        if (_busy) return;
        MarkBusy(true);
        try
        {
            string text = path == null ? _readCitation() : await SourceContribution.ReadAsync(path,_closing.Token);
            var reference = SourceContribution.Parse(text);
            SetStatus("Beleg wird im geöffneten Archiv geprüft …");
            var verified = await Task.Run(() => SourceContribution.Verify(_store,reference,_closing.Token));
            if (verified.Index < 0) { SetStatus(verified.Status); return; }
            SelectSource(reference.ChatId,verified.Index+1,null,verified.Original,reference.Role,verified.Status);
        }
        catch (DecoderFallbackException) { SetStatus("Die Belegdatei enthält ungültiges UTF-8."); }
        catch (FormatException error) { SetStatus(error.Message); }
        catch (OperationCanceledException) { SetStatus("Belegprüfung abgebrochen."); }
        catch (Exception error) { ShowError("Belegprüfung fehlgeschlagen",error); }
        finally { MarkBusy(false); }
    }

    private async Task OpenCitations(string[] paths)
    {
        if (_busy) return;
        MarkBusy(true);
        try
        {
            SetStatus($"Belegprüfung · 0/{paths.Length} Dateien");
            var progress = new Progress<int>(n=>SetStatus($"Belegprüfung · {n}/{paths.Length} Dateien"));
            var results = await Task.Run(()=>SourceContribution.VerifyFiles(_store,paths,_closing.Token,progress));
            using var dialog = new CitationBatchWindow(results, DateTimeOffset.Now,
                _store is AndroidFullBackup ? "Android-Vollbackup" : "Windows-Arbeitsarchiv");
            if (dialog.ShowDialog(this)==DialogResult.OK && dialog.SelectedSource is { } source)
                SelectSource(source.ChatId!,source.Index+1,null,expectedRole:source.Role,
                    verifiedStatus:source.Status,expectedDigest:source.Digest);
        }
        catch (OperationCanceledException) { SetStatus("Belegprüfung abgebrochen."); }
        catch (Exception error) { ShowError("Belegprüfung fehlgeschlagen",error); }
        finally { MarkBusy(false); }
    }

    private void UpdateNavigation()
    {
        _previous.Enabled = !_wholeChat && _passageIndex > 0;
        _next.Enabled = !_wholeChat && _passageIndex + 1 < _passages.Count;
        _previous.Visible = _next.Visible = !_linkedSource;
        _context.Visible = !_wholeChat && _passages.Count > 0 && _currentMessages.Count > 1;
        _context.Text = _showContext ? "Kontext ausblenden" : "Kontext zeigen";
        _saveCitation.Visible = _cite.Visible = !_wholeChat && _passages.Count > 0;
        _toggleView.Enabled = _passages.Count > 0;
        _toggleView.Text = _wholeChat ? "Zur Fundstelle" : "Ganzer Chat";
    }

    private void ChangeCategory(string category)
    {
        if (_list.SelectedItem is not ChatRow row) return;
        ((ArchiveStore)_store).SetCategory(row.Entry.Id, category);
        PopulateList();
    }

    private void MarkBusy(bool value)
    {
        _busy = value;
        _navigation.Enabled = !value;
        if (!value && _closing.IsCancellationRequested) { _closing.Dispose(); _closing = new(); }
        foreach (var button in _busyButtons) button.Enabled = !value;
        _query.Enabled = !value;
        _category.Enabled = !value;
        _list.Enabled = !value;
        UpdateNavigation();
    }

    private async Task ImportFiles()
    {
        if (_busy) return;
        using var picker = new OpenFileDialog
        {
            Filter = "ChatGPT-Exporte (*.json;*.zip)|*.json;*.zip|Alle Dateien (*.*)|*.*",
            Multiselect = true, Title = "ChatGPT conversations*.json oder Export-ZIP auswählen"
        };
        if (picker.ShowDialog(this) != DialogResult.OK) return;
        await ImportSelected(picker.FileNames);
    }

    private async Task ImportFolder()
    {
        if (_busy) return;
        using var picker = new FolderBrowserDialog { Description = "Einmal einen Ordner auswählen; Unterordner werden rekursiv durchsucht" };
        if (picker.ShowDialog(this) != DialogResult.OK) return;
        string[] files;
        try
        {
            files = await Task.Run(() => Directory.EnumerateFiles(picker.SelectedPath, "*.*", SearchOption.AllDirectories)
                .Where(file => ArchiveStore.IsConversationJson(Path.GetFileName(file)) ||
                    file.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)).ToArray());
        }
        catch (Exception exception) { ShowError("Ordner konnte nicht durchsucht werden", exception); return; }
        if (files.Length == 0) { MessageBox.Show(this, "Keine conversations*.json oder ZIP-Dateien gefunden."); return; }
        if (MessageBox.Show(this, $"{files.Length} potenzielle Exportdateien gefunden.\n\nJetzt lokal importieren?",
                "Import bestätigen", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        await ImportSelected(files);
    }

    private async Task ImportSelected(IEnumerable<string> files)
    {
        MarkBusy(true);
        try
        {
            SetStatus("Import läuft …");
            var progress = new Progress<ImportCounts>(counts => SetStatus("Import: " + counts));
            var counts = await Task.Run(() => ((ArchiveStore)_store).ImportAsync(files,
                value => ((IProgress<ImportCounts>)progress).Report(value)));
            _searchResults = null;
            PopulateList();
            MessageBox.Show(this, counts + $"\n\nGesamter Chatbestand: {_store.Count}", "Import abgeschlossen",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception exception) { ShowError("Import nicht vollständig", exception); }
        finally { MarkBusy(false); PopulateList(); }
    }

    private async Task Search()
    {
        if (_busy) return;
        string query = _query.Text.Trim();
        if (query.Length == 0) { _searchResults = null; PopulateList(); return; }
        MarkBusy(true);
        SetStatus($"Suche in {_store.Count} Chats nach „{query}“ …");
        try
        {
            _searchResults = await Task.Run(() => _store.SearchAsync(_store.Snapshot(), query,
                _closing.Token));
            _submittedQuery = query;
        }
        catch (OperationCanceledException) { SetStatus("Suche abgebrochen."); return; }
        catch (Exception exception) { ShowError("Suche fehlgeschlagen", exception); return; }
        finally { MarkBusy(false); }
        PopulateList();
    }

    private void CopyChat()
    {
        if (_current == null) return;
        Clipboard.SetText(ArchiveStore.Markdown(_current, _currentMessages));
        SetStatus("Vollständiger sichtbarer Gesprächspfad in die Zwischenablage kopiert");
    }

    private void ExportSelected(bool forceJson = false)
    {
        if (_current == null) { MessageBox.Show(this, "Bitte zuerst einen Chat auswählen."); return; }
        using var dialog = new SaveFileDialog
        {
            FileName = SafeName(_current.Title),
            Filter = forceJson ? "JSON-Original (*.json)|*.json" :
                "Markdown (*.md)|*.md|Text (*.txt)|*.txt|HTML (*.html)|*.html|JSON-Original (*.json)|*.json"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            string extension = Path.GetExtension(dialog.FileName).ToLowerInvariant();
            string content = extension switch
            {
                ".json" => _store.OriginalJson(_current),
                ".html" => HtmlExport(_current, _currentMessages),
                _ => ArchiveStore.Markdown(_current, _currentMessages)
            };
            File.WriteAllText(dialog.FileName, content, new UTF8Encoding(false));
            SetStatus("Chat gespeichert: " + dialog.FileName);
        }
        catch (Exception exception) { ShowError("Export fehlgeschlagen", exception); }
    }

    private static string SafeName(string name)
    {
        foreach (char invalid in Path.GetInvalidFileNameChars()) name = name.Replace(invalid, '_');
        return name.Length > 80 ? name[..80] : name;
    }

    private static string HtmlExport(ArchiveEntry item, IReadOnlyList<VisibleMessage> messages)
    {
        var sb = new StringBuilder("<!doctype html><html lang=\"de\"><meta charset=\"utf-8\">");
        sb.Append("<title>").Append(System.Net.WebUtility.HtmlEncode(item.Title)).Append("</title>")
            .Append("<style>body{max-width:1000px;margin:2em auto;padding:1em;background:#08111c;color:#e6eff8;font:18px Segoe UI,sans-serif}article{background:#152230;border-radius:9px;padding:1em;margin:1em 0}pre{white-space:pre-wrap;overflow-wrap:anywhere;font:inherit}h2{color:#74bcf4}</style>")
            .Append("<h1>").Append(System.Net.WebUtility.HtmlEncode(item.Title)).Append("</h1>");
        for (int i = 0; i < messages.Count; i++)
            sb.Append("<article><h2>").Append(i + 1).Append(". ").Append(messages[i].Role)
                .Append("</h2><pre>").Append(System.Net.WebUtility.HtmlEncode(messages[i].Body))
                .Append("</pre></article>");
        return sb.Append("</html>").ToString();
    }

    private async Task Backup()
    {
        if (_busy) return;
        using var dialog = new SaveFileDialog
        {
            Filter = "ZIP-Archiv (*.zip)|*.zip",
            FileName = $"UniverseLab-ChatArchiv-Win11-{DateTime.Now:yyyy-MM-dd}.zip"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        MarkBusy(true);
        try
        {
            var report = new Progress<(int, int)>(tuple => SetStatus($"ZIP-Sicherung: {tuple.Item1}/{tuple.Item2}"));
            await Task.Run(() => ((ArchiveStore)_store).BackupAsync(dialog.FileName,
                (done, total) => ((IProgress<(int, int)>)report).Report((done, total)), CancellationToken.None));
            MessageBox.Show(this, "Archiv lokal gesichert.\n\n" + dialog.FileName,
                "ZIP-Sicherung abgeschlossen", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception exception) { ShowError("ZIP-Sicherung fehlgeschlagen", exception); }
        finally { MarkBusy(false); }
    }

    private string? PickFullBackup(string title)
    {
        using var picker = new OpenFileDialog { Filter = "Android-Vollbackup (*.zip)|*.zip", Title = title };
        return picker.ShowDialog(this) == DialogResult.OK ? picker.FileName : null;
    }

    private async Task OpenFullBackup(string? recentPath = null)
    {
        if (_busy || _store is not ArchiveStore local) return;
        string? path = recentPath ?? PickFullBackup("ChatArchiv-Vollbackup vom Smartphone öffnen");
        if (path == null) return;
        MarkBusy(true);
        SetStatus("Vollbackup wird gelesen und geprüft …");
        try
        {
            var progress = new Progress<(int, int)>(p => SetStatus($"Prüfsummen: {p.Item1}/{p.Item2} Dateien"));
            Task<AndroidFullBackup> Read(string file) => Task.Run(() => AndroidFullBackup.Open(file, _closing.Token,
                (n,total) => ((IProgress<(int,int)>)progress).Report((n,total))));
            AndroidFullBackup verified;
            try { verified = await Read(path); }
            catch (Exception error) when (recentPath != null && (error is FileNotFoundException or DirectoryNotFoundException))
            {
                SetStatus("Die letzte Sicherung wurde am gemerkten Ort nicht gefunden.");
                path = PickFullBackup("Letzte Sicherung nicht gefunden – Vollbackup am neuen Ort wählen");
                if (path == null) return;
                verified = await Read(path);
            }
            using var archive = verified;
            using var window = new MainWindow(archive);
            _recentBackupPath = path;
            _recentBackupButton!.Visible = true;
            bool saved = true;
            try { await local.RememberBackupAsync(path); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { saved = false; }
            window.ShowDialog(this);
            SetStatus(saved ? $"Zuletzt geöffnet: {Path.GetFileName(path)}"
                : "Sicherung geöffnet. Der Dateipfad konnte für den nächsten Start nicht gespeichert werden.");
        }
        catch (OperationCanceledException) { SetStatus("Öffnen abgebrochen."); }
        catch (Exception error) { ShowError("Vollbackup konnte nicht geöffnet werden", error); }
        finally { MarkBusy(false); }
    }

    private async Task CompareBackup(AndroidFullBackup current)
    {
        if (_busy) return;
        string? path = PickFullBackup("Älteres Android-Vollbackup als Ausgangssicherung wählen");
        if (path == null) return;
        MarkBusy(true);
        SetStatus("Ausgangssicherung wird geprüft …");
        try
        {
            var result = await Task.Run(() => {
                using var baseline = AndroidFullBackup.Open(path, _closing.Token);
                return BackupComparison.Compare(baseline, current, _closing.Token);
            });
            using var dialog = new BackupComparisonWindow(path, current.FilePath, result);
            dialog.ShowDialog(this);
            SetStatus($"Vergleich abgeschlossen · {result.Changes.Count} Chats mit Unterschieden");
        }
        catch (OperationCanceledException) { SetStatus("Vergleich abgebrochen."); }
        catch (Exception error) { ShowError("Backupvergleich fehlgeschlagen", error); }
        finally { MarkBusy(false); }
    }

    private void ShowVersions(AndroidFullBackup snapshot)
    {
        if (_current == null) { MessageBox.Show(this,"Wähle zuerst ein Gespräch."); return; }
        var versions = snapshot.HistoricalVersions(_current);
        if (versions.Count == 0) { MessageBox.Show(this,"Für dieses Gespräch enthält die Sicherung keine Altversion."); return; }
        using var dialog = new Form { Text="Altversionen · " + _current.Title, Size=new Size(850,650), StartPosition=FormStartPosition.CenterParent };
        var menu = new ComboBox { Dock=DockStyle.Top, DropDownStyle=ComboBoxStyle.DropDownList };
        var reader = new RichTextBox { Dock=DockStyle.Fill, ReadOnly=true, DetectUrls=false };
        foreach (var name in versions) menu.Items.Add("SHA-256  " + name.Split('-')[^1][..64]);
        menu.SelectedIndexChanged += (_,_) => {
            try { reader.Text = ArchiveStore.Markdown(_current,snapshot.VersionMessages(versions[menu.SelectedIndex],_current.Id)); }
            catch (Exception ex) { reader.Text="Altversion nicht lesbar: " + ex.Message; }
        };
        dialog.Controls.Add(reader); dialog.Controls.Add(menu); menu.SelectedIndex=0;
        dialog.ShowDialog(this);
    }

    private void ShowRegister(AndroidFullBackup snapshot)
    {
        using var dialog = new Form { Text = "Forschungsregister", Size = new Size(900,620), StartPosition=FormStartPosition.CenterParent };
        var rows = new ListBox { Dock=DockStyle.Top, Height=230, HorizontalScrollbar=true };
        var details = new RichTextBox { Dock=DockStyle.Fill, ReadOnly=true, DetectUrls=false };
        var open = new Button { Dock=DockStyle.Bottom, Text="Originalbeitrag öffnen", Height=40, Enabled=false };
        rows.SelectedIndexChanged += (_,_) => {
            if (rows.SelectedItem is not RegisterItem row) return;
            details.Text = row.Excerpt + Environment.NewLine + Environment.NewLine + row.Note;
            open.Enabled = true;
        };
        open.Click += (_,_) => { if (rows.SelectedItem is RegisterItem row) { dialog.Close(); SelectById(row.ChatId,row.Number); } };
        foreach (var item in snapshot.Register) rows.Items.Add(item);
        if (rows.Items.Count > 0) rows.SelectedIndex = 0;
        else details.Text = "In diesem Backup gibt es keine gespeicherten Registereinträge.";
        dialog.Controls.Add(details); dialog.Controls.Add(rows); dialog.Controls.Add(open);
        dialog.ShowDialog(this);
    }

    private async Task OpenAtlas()
    {
        if (_busy) return;
        MarkBusy(true);
        SetStatus("Projektübersicht wird erstellt …");
        try
        {
            var progress = new Progress<(int Done,int Total)>(p => SetStatus($"Projektübersicht · {p.Done}/{p.Total} Chats"));
            var result = await Task.Run(() => ProjectAtlas.Scan(_store, _closing.Token,
                (n,total) => ((IProgress<(int,int)>)progress).Report((n,total))));
            using var atlas = new AtlasWindow(result.Chats,result.Skipped);
            SetStatus($"{result.Chats.Count} aktive Chats ausgewertet · {result.Skipped} nicht lesbar");
            if (atlas.ShowDialog(this) == DialogResult.OK && atlas.Source is { } source)
                SelectSource(source.Chat.Chat.Id,source.Passage.Number,source.Passage);
        }
        catch (OperationCanceledException) { SetStatus("Projektübersicht abgebrochen."); }
        catch (Exception error) { ShowError("Projektübersicht konnte nicht geöffnet werden",error); }
        finally { MarkBusy(false); }
    }

    private async Task OpenNavigator()
    {
        if (_busy) return;
        using var choose = new Form { Text="Forschungsprüfung", ClientSize=new Size(370,170), StartPosition=FormStartPosition.CenterParent, FormBorderStyle=FormBorderStyle.FixedDialog };
        var options = new FlowLayoutPanel { Dock=DockStyle.Fill, FlowDirection=FlowDirection.TopDown, Padding=new Padding(16), WrapContents=false };
        var mode = new ComboBox { Width=325, DropDownStyle=ComboBoxStyle.DropDownList };
        mode.Items.AddRange(["Vollprüfung · alle sichtbaren Beiträge", "Schnellprüfung · letzte 350 Beiträge"]);
        mode.SelectedIndex=0;
        var scope = new ComboBox { Width=325, DropDownStyle=ComboBoxStyle.DropDownList };
        scope.Items.AddRange(["UniverseLab", "Alle aktiven Chats"]); scope.SelectedIndex=0;
        var start = new Button { Text="Prüfen", AutoSize=true, DialogResult=DialogResult.OK };
        options.Controls.Add(mode); options.Controls.Add(scope); options.Controls.Add(start);
        choose.Controls.Add(options); choose.AcceptButton=start;
        if (choose.ShowDialog(this) != DialogResult.OK) return;
        var source = _store.Snapshot().Where(e => !AndroidFullBackup.IsTrash(e) && (scope.SelectedIndex==1 || e.Category=="projekt")).ToList();
        bool full = mode.SelectedIndex == 0;
        MarkBusy(true);
        try
        {
            var report = new Progress<(int,int)>(p => SetStatus($"Forschungsprüfung: {p.Item1}/{p.Item2} Chats"));
            var findings = await Task.Run(() => ResearchScanner.Scan(_store,source,
                (n,total) => ((IProgress<(int,int)>)report).Report((n,total)), _closing.Token, full));
            SetStatus($"{source.Count} Chats geprüft · {findings.Count} heuristische Fundstellen");
            using var browser = new FindingsWindow(findings, SelectById);
            browser.ShowDialog(this);
        }
        catch (OperationCanceledException) { SetStatus("Prüfung abgebrochen."); }
        catch (Exception error) { ShowError("Prüfung unvollständig",error); }
        finally { MarkBusy(false); }
    }

    private void SelectById(string id, int number) => SelectSource(id, number, null);

    private void SelectSource(string id, int number, AtlasPassage? quote, string? expectedBody = null,
        string? expectedRole = null, string? verifiedStatus = null,string? expectedDigest = null)
    {
        _searchResults = null;
        var item = _store.Snapshot().FirstOrDefault(e => e.Id == id);
        if (item == null) { MessageBox.Show(this,"Der Quellchat fehlt in diesem Bestand."); return; }
        _category.SelectedIndex = AndroidFullBackup.IsTrash(item) ? 3 : 0;
        PopulateList();
        for (int i=0; i<_list.Items.Count; i++)
            if ((_list.Items[i] as ChatRow)?.Entry.Id == id) { _list.SelectedIndex=i; break; }
        if (number<1 || number>_currentMessages.Count) { SetStatus("Der verknüpfte Beitrag fehlt in dieser Fassung."); return; }
        if (quote != null && (_current?.Id != id || !quote.Matches(_currentMessages)))
        { SetStatus("Die Quellfassung hat sich geändert. Bitte die Projektübersicht erneut öffnen."); return; }
        var message = _currentMessages[number-1];
        if (expectedRole != null && (_current?.Id != id || message.Role != expectedRole ||
            (expectedBody != null && message.Body != expectedBody) ||
            (expectedDigest != null && SourceContribution.TextHash(message.Body) != expectedDigest)))
        { SetStatus("Die Quelle hat sich während der Prüfung geändert. Bitte erneut prüfen."); return; }
        int offset = quote == null ? 0 : message.Body.IndexOf(quote.Text,StringComparison.Ordinal);
        _passages = [new(number-1, offset, quote?.Text.Length ?? 0)];
        _linkedSource = true;
        _navigation.Visible = true;
        ShowPassage(0);
        if (verifiedStatus != null) SetStatus(verifiedStatus);
    }

    private void ShowError(string caption, Exception exception)
    {
        MessageBox.Show(this, exception.Message, caption, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        SetStatus(caption + ": " + exception.Message);
    }
}

public sealed class FindingsWindow : Form
{
    private readonly ListView _list = new();
    private readonly RichTextBox _details = new();
    private readonly List<ResearchFinding> _findings;
    private readonly Action<string,int> _openChat;

    public FindingsWindow(List<ResearchFinding> findings, Action<string,int> openChat)
    {
        _findings = findings;
        _openChat = openChat;
        Text = "UniverseLab – Forschungsnavigator [HEURISTISCH]";
        Width = 1100;
        Height = 750;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Color.FromArgb(8, 17, 28);
        ForeColor = Color.FromArgb(230, 239, 248);
        Font = new Font("Segoe UI", 10f);
        var label = new Label
        {
            Dock = DockStyle.Top, Height = 55, ForeColor = Color.FromArgb(116, 188, 244),
            Padding = new Padding(10, 8, 0, 0),
            Text = $"{findings.Count} heuristische Hinweise · historische Aussagen, nicht bestätigte heutige Forschungslücken"
        };
        _list.Name = "Gespräche";
        _list.Dock = DockStyle.Top;
        _list.Height = 290;
        _list.View = View.Details;
        _list.FullRowSelect = true;
        _list.CheckBoxes = true;
        _list.BackColor = Color.FromArgb(21, 34, 48);
        _list.ForeColor = ForeColor;
        _list.Columns.Add("Art", 130);
        _list.Columns.Add("Quellchat", 490);
        _list.Columns.Add("Beitrag", 85);
        _list.Columns.Add("Signal", 180);
        foreach (var finding in findings)
        {
            var item = new ListViewItem([finding.Kind, finding.ChatTitle, finding.Number.ToString(), finding.Signal])
            {
                Tag = finding, Checked = false
            };
            _list.Items.Add(item);
        }
        _list.SelectedIndexChanged += (_, _) => ShowFinding();
        _list.DoubleClick += (_, _) => OpenSelected();

        _details.Dock = DockStyle.Fill;
        _details.ReadOnly = true;
        _details.BackColor = Color.FromArgb(21, 34, 48);
        _details.ForeColor = ForeColor;
        _details.BorderStyle = BorderStyle.None;
        _details.Font = new Font("Segoe UI", 11f);
        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 60, Padding = new Padding(8) };
        bottom.Controls.Add(MakeButton("Quellchat öffnen", (_, _) => OpenSelected()));
        bottom.Controls.Add(MakeButton("Erste 12 markieren", (_, _) =>
        {
            for (int i = 0; i < _list.Items.Count; i++) _list.Items[i].Checked = i < 12;
        }));
        bottom.Controls.Add(MakeButton("Übergabe kopieren", (_, _) =>
        {
            var selected = _list.CheckedItems.Cast<ListViewItem>().Select(item => (ResearchFinding)item.Tag!).Take(12).ToList();
            if (selected.Count == 0) { MessageBox.Show(this, "Bitte bis zu 12 Fundstellen ankreuzen."); return; }
            Clipboard.SetText(ResearchScanner.Handoff(selected));
            MessageBox.Show(this, $"{selected.Count} Fundstellen für einen neuen Chat kopiert.");
        }));
        bottom.Controls.Add(MakeButton("Übergabe speichern", (_, _) =>
        {
            var selected = _list.CheckedItems.Cast<ListViewItem>().Select(item => (ResearchFinding)item.Tag!).Take(12).ToList();
            if (selected.Count == 0) { MessageBox.Show(this, "Bitte Fundstellen ankreuzen."); return; }
            using var picker = new SaveFileDialog { FileName = "UniverseLab-Uebergabe.md", Filter = "Markdown (*.md)|*.md" };
            if (picker.ShowDialog(this) == DialogResult.OK)
                File.WriteAllText(picker.FileName, ResearchScanner.Handoff(selected), new UTF8Encoding(false));
        }));
        Controls.Add(_details);
        Controls.Add(bottom);
        Controls.Add(_list);
        Controls.Add(label);
    }

    private Button MakeButton(string title, EventHandler action)
    {
        var button = new Button
        {
            Text = title, Height = 38, AutoSize = true, Padding = new Padding(9, 1, 9, 1),
            BackColor = Color.FromArgb(21, 34, 48), ForeColor = Color.FromArgb(116, 188, 244),
            FlatStyle = FlatStyle.Flat
        };
        button.Click += action;
        return button;
    }

    private void ShowFinding()
    {
        if (_list.SelectedItems.Count == 0) return;
        var finding = (ResearchFinding)_list.SelectedItems[0].Tag!;
        _details.Text = $"[{finding.Kind}] {finding.ChatTitle}\n\n"
            + $"Chat-ID: {finding.ChatId}\nBeitrag: {finding.Number} ({finding.Role})\nSignal: {finding.Signal}\n\n"
            + finding.Excerpt + "\n\n[HEURISTISCH] Stand nicht verifiziert. Originalchat und aktuellen Kanon abgleichen.";
    }

    private void OpenSelected()
    {
        if (_list.SelectedItems.Count == 0) return;
        var hit = (ResearchFinding)_list.SelectedItems[0].Tag!;
        string id = hit.ChatId; int number = hit.Number;
        Close();
        _openChat(id, number);
    }
}
