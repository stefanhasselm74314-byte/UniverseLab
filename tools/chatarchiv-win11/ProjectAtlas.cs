using System.Text.Json;
using System.Text.RegularExpressions;

namespace UniverseLab.ChatArchiv.Win11;

internal sealed record AtlasPassage(int Number, string Role, string Label, string Text)
{
    internal bool Matches(IReadOnlyList<VisibleMessage> messages) =>
        Number > 0 && Number <= messages.Count && messages[Number - 1].Role == Role &&
        messages[Number - 1].Body.Contains(Text, StringComparison.Ordinal);
    public override string ToString() => $"Beitrag {Number} · {(Role == "user" ? "Nutzer" : "Assistent")} · {Label}";
}

internal sealed record AtlasChat(ArchiveEntry Chat, string[] Topics, bool Manual, AtlasPassage[] Passages)
{
    public override string ToString() => Chat.Title;
}

internal static class ProjectAtlas
{
    private static Regex Words(string alternatives) => new(
        @"(?<![\p{L}\p{N}])(?:" + alternatives + @")(?![\p{L}\p{N}])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly (string Name, Regex Terms)[] Topics = [
        ("UniverseLab", Words("universelab|hyperzeit|hzt(?:-m0|-full)?|hpvs|2t-0[0-9]|gravitation|quantenmechanik")),
        ("Küche", Words("küche|küchen[a-zäöüß]*|speisepl[aä]n[a-z]*|garzeiten|konvektomat|warenanforderung[a-z]*|rezept[a-z]*")),
        ("Fotografie & Bildbearbeitung", Words("fotolabor|bildanimator|kamera[a-z]*|camera2|fotofilter|fotografie|bildbearbeitung")),
        ("Lernplattform", Words("lernplattform|curriculum|lernmodul[a-z]*|lernziel[a-z]*|kompetenzbaum|lehrplan")),
        ("ChatArchiv", Words("chatarchiv|chat-archiv|forschungsnavigator|chatbackup|chat-export|chatgpt-export")),
        ("Audio & Musik", Words("gitarre[a-z]*|kopfhörer|poweramp|aptx|musik|equalizer|audio")),
        ("Android & Windows", Words("android|windows|apk|winforms|kotlin|gradle"))
    ];
    private static readonly Regex Correction = Words("korrektur|korrigiert|widerrufen|zurückgenommen|überholt");
    private static readonly Regex Pending = Words("offen|ausstehend|ungeklärt|todo|noch zu prüfen|noch offen");
    private static readonly Regex Result = Words("beschlossen|getestet|erstellt|abgeschlossen|bestätigt|wiederhergestellt");
    private static readonly Regex Negation = Words(@"nicht|nie|kein\w*|unbestätigt");

    internal static (List<AtlasChat> Chats, int Skipped) Scan(IArchiveReader store, CancellationToken token, Action<int,int>? progress = null)
    {
        var entries = store.Snapshot().Where(e => !AndroidFullBackup.IsTrash(e)).ToList();
        var rows = new List<AtlasChat>();
        int skipped = 0;
        foreach (var chat in entries)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var manual = (store as AndroidFullBackup)?.ProjectTags.GetValueOrDefault(chat.Id);
                rows.Add(Summarize(chat, store.Messages(chat), manual, token));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            { skipped++; }
            int done = rows.Count + skipped;
            if (done == 1 || done == entries.Count || done % 10 == 0) progress?.Invoke(done, entries.Count);
        }
        return (rows, skipped);
    }

    internal static AtlasChat Summarize(ArchiveEntry chat, List<VisibleMessage> messages, string[]? manual, CancellationToken token)
    {
        var scores = Topics.Select(t => t.Terms.IsMatch(chat.Title) ? 8 : 0).ToArray();
        var bodyHits = new int[Topics.Length];
        AtlasPassage? first = null, latest = null, change = null, open = null, done = null;
        for (int i = 0; i < messages.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var message = messages[i];
            for (int j = 0; j < Topics.Length; j++)
                if (bodyHits[j] < 4 && Topics[j].Terms.IsMatch(message.Body)) { scores[j]++; bodyHits[j]++; }

            using var reader = new StringReader(message.Body);
            while (reader.ReadLine() is string line)
            {
                token.ThrowIfCancellationRequested();
                line = line.Trim();
                if (line.Length == 0) continue;
                AtlasPassage Quote(string label, int at)
                {
                    int start = Math.Max(0, at - 80);
                    int end = start + Math.Min(300, line.Length - start);
                    if (start > 0 && char.IsLowSurrogate(line[start])) start--;
                    if (end < line.Length && char.IsLowSurrogate(line[end])) end--;
                    return new(i + 1, message.Role, label, line[start..end]);
                }
                Match match = Correction.Match(line);
                if (match.Success) change = Quote("Korrekturhinweis", match.Index);
                else if ((match = Pending.Match(line)).Success) open = Quote("Aussage zum Prüfstand", match.Index);
                else if ((match = Result.Match(line)).Success && !Negation.IsMatch(line)) done = Quote("Berichtetes Ergebnis", match.Index);
                first ??= Quote("Einstieg", 0);
                if (latest == null || line.Length >= 18) latest = Quote("Aus dem Verlauf", 0);
            }
        }
        bool assigned = manual is { Length: > 0 };
        string[] topics = assigned ? manual! : Enumerable.Range(0, Topics.Length)
            .Where(i => scores[i] > 0).OrderByDescending(i => scores[i]).Take(3).Select(i => Topics[i].Name)
            .DefaultIfEmpty("Ohne Themenzuordnung").ToArray();
        var passages = new[] { change, open, done, first, latest }.OfType<AtlasPassage>()
            .DistinctBy(q => (q.Number,q.Text)).OrderBy(q => q.Number).ToArray();
        return new(chat, topics, assigned, passages);
    }
}
