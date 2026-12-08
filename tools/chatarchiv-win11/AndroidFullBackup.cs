using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace UniverseLab.ChatArchiv.Win11;

public interface IArchiveReader
{
    int Count { get; }
    List<ArchiveEntry> Snapshot();
    List<VisibleMessage> Messages(ArchiveEntry item);
    string OriginalJson(ArchiveEntry item);
    Task<List<ArchiveEntry>> SearchAsync(IEnumerable<ArchiveEntry> entries, string query, CancellationToken token);
}

internal sealed record RegisterItem(string ChatId, int Number, string Title, string Stage, string State, string Note, string Excerpt)
{
    public override string ToString() => $"{Stage} · {State} · {Title} · Beitrag {Number}";
}

internal sealed class AndroidFullBackup : IArchiveReader, IDisposable
{
    private readonly ZipArchive zip;
    private readonly Dictionary<string, ArchiveEntry> chats = new(StringComparer.Ordinal);
    internal List<RegisterItem> Register { get; } = [];
    internal Dictionary<string,string[]> ProjectTags { get; } = new(StringComparer.Ordinal);
    internal int ProjectCount { get; private set; }
    internal int TrashCount { get; private set; }
    internal int ActiveCount => Count - TrashCount;
    internal int OtherCount => ActiveCount - ProjectCount;
    internal int Versions { get; private set; }
    private static readonly Regex PayloadName = new(@"\A(index\.json|research-register\.json|conversations/[a-f0-9]{64}\.(json|search)|conversation-versions/[a-f0-9]{64}-[a-f0-9]{64}\.json)\z");
    internal string FilePath { get; }
    private AndroidFullBackup(ZipArchive zip, string path)
    {
        this.zip = zip;
        FilePath = path;
    }
    public void Dispose() => zip.Dispose();
    public int Count => chats.Count;

    internal static AndroidFullBackup Open(string path, CancellationToken token, Action<int,int>? progress = null)
    {
        var archive = new AndroidFullBackup(ZipFile.OpenRead(path), path);
        try { archive.Verify(token, progress); return archive; }
        catch { archive.Dispose(); throw; }
    }

    private JsonDocument ReadJson(string path, long limit)
    {
        var entry = zip.GetEntry(path) ?? throw new InvalidDataException("Im Vollbackup fehlt " + path);
        if (entry.Length > limit) throw new InvalidDataException("Zu große Metadatendatei: " + path);
        using var input = entry.Open();
        return JsonDocument.Parse(input, new JsonDocumentOptions { MaxDepth = 128 });
    }

    private void Verify(CancellationToken token, Action<int,int>? progress)
    {
        const long GiB = 1024L * 1024 * 1024;
        if (zip.Entries.Count > 30001) throw new InvalidDataException("Zu viele Dateien im Vollbackup.");
        var unique = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in zip.Entries)
            if (!unique.Add(e.FullName) || (e.FullName != "manifest.json" && !PayloadName.IsMatch(e.FullName)))
                throw new InvalidDataException("Unerwarteter oder doppelter Dateiname im Vollbackup.");
        using var manifest = ReadJson("manifest.json", 8 * 1024 * 1024);
        var m = manifest.RootElement;
        if (m.GetProperty("format").GetString() != "universelab-chatarchiv-full" || m.GetProperty("version").GetInt32() != 1)
            throw new InvalidDataException("Ein Android-Vollbackup der Version 1 wird benötigt.");
        var hashes = new Dictionary<string,string>(StringComparer.Ordinal);
        var buffer = new byte[131072];
        long total = 0;
        var files = m.GetProperty("files");
        if (files.GetArrayLength() != zip.Entries.Count - 1) throw new InvalidDataException("Dateiliste unvollständig.");
        foreach (var f in files.EnumerateArray())
        {
            token.ThrowIfCancellationRequested();
            string name = f.GetProperty("path").GetString() ?? "";
            var e = zip.GetEntry(name);
            if (e == null || name == "manifest.json" || e.Length != f.GetProperty("bytes").GetInt64()
                || e.Length > 3 * GiB || e.Length > 12 * GiB - total)
                throw new InvalidDataException("Unstimmige Dateigröße oder fehlender Inhalt: " + name);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using var input = e.Open();
            long count = 0;
            int n;
            while ((n = input.Read(buffer)) > 0)
            {
                token.ThrowIfCancellationRequested();
                count += n;
                if (count > e.Length) throw new InvalidDataException("Größenabweichung: " + name);
                hash.AppendData(buffer, 0, n);
            }
            string digest = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
            if (count != e.Length || digest != f.GetProperty("sha256").GetString() || !hashes.TryAdd(name, digest))
                throw new InvalidDataException("Prüfsumme oder Dateiliste fehlerhaft: " + name);
            if (name.StartsWith("conversation-versions/", StringComparison.Ordinal))
            {
                if (!name.EndsWith("-" + digest + ".json", StringComparison.Ordinal)) throw new InvalidDataException("Altversion mit falschem Inhalt.");
                Versions++;
            }
            total += count;
            if (hashes.Count % 20 == 0) progress?.Invoke(hashes.Count, files.GetArrayLength());
        }
        using var index = ReadJson("index.json", 32 * 1024 * 1024);
        int missingSearch = 0;
        foreach (var row in index.RootElement.EnumerateArray())
        {
            var id = row.GetProperty("id").GetString() ?? "";
            var filename = row.GetProperty("file").GetString() ?? "";
            var expected = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id))).ToLowerInvariant() + ".json";
            if (id.Length == 0 || filename != expected || !hashes.TryGetValue("conversations/" + filename, out var digest))
                throw new InvalidDataException("Gesprächsindex stimmt nicht mit den Chatdateien überein.");
            var storedDigest = row.GetPropertyOrDefault("digest").GetStringOrNull();
            if (!string.IsNullOrEmpty(storedDigest) && storedDigest != digest) throw new InvalidDataException("Index-Prüfsumme stimmt nicht.");
            var e = new ArchiveEntry { Id=id, File=filename, Digest=digest,
                Title=row.GetPropertyOrDefault("title").GetStringOrNull() ?? "Ohne Titel",
                Category=row.GetPropertyOrDefault("category").GetStringOrNull() ?? "andere",
                Created=row.GetPropertyOrDefault("created").GetNumberOrZero() };
            if (!chats.TryAdd(id, e)) throw new InvalidDataException("Doppelte Chat-ID.");
            if (IsTrash(e)) TrashCount++;
            else if (e.Category == "projekt") ProjectCount++;
            else if (e.Category != "andere") throw new InvalidDataException("Unbekannte Kategorie.");
            if (!hashes.ContainsKey("conversations/" + Path.ChangeExtension(filename,"search"))) missingSearch++;
        }
        if (TrashCount != m.GetProperty("trash").GetInt32() || ActiveCount != m.GetProperty("active").GetInt32() ||
            Versions != m.GetProperty("historical_versions").GetInt32() || missingSearch != m.GetProperty("missing_search_indexes").GetInt32() ||
            hashes.Keys.Count(p => p.StartsWith("conversations/")) != 2 * Count - missingSearch)
            throw new InvalidDataException("Die Bestandszahlen stimmen nicht überein.");
        if (zip.GetEntry("research-register.json") != null)
        {
            using var reg = ReadJson("research-register.json", 16 * 1024 * 1024);
            var root = reg.RootElement;
            if (root.GetProperty("format").GetString() != "universelab-research-register" || root.GetProperty("version").GetInt32() != 1)
                throw new InvalidDataException("Unbekanntes Registerformat.");
            if (root.TryGetProperty("project_tags", out var tags) && tags.ValueKind == JsonValueKind.Object)
                foreach (var item in tags.EnumerateObject())
                {
                    if (!chats.ContainsKey(item.Name) || item.Value.ValueKind != JsonValueKind.Array) continue;
                    var names = item.Value.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String)
                        .Select(v => v.GetString()!).Where(v => v.Length is > 0 and <= 80 && !v.Any(char.IsControl))
                        .Distinct(StringComparer.Ordinal).Take(20).ToArray();
                    if (names.Length > 0) ProjectTags[item.Name] = names;
                }
            foreach (var row in root.GetProperty("entries").EnumerateArray())
            {
                string Value(string key) => row.GetPropertyOrDefault(key).GetStringOrNull() ?? "";
                string id = Value("chat_id");
                Register.Add(new(id, row.GetProperty("message_number").GetInt32(), chats.GetValueOrDefault(id)?.Title ?? Value("chat_title_snapshot"),
                    Value("stage"), Value("state"), Value("note"), Value("excerpt")));
            }
        }
    }

    internal List<string> HistoricalVersions(ArchiveEntry item)
    {
        string prefix = "conversation-versions/" + Path.GetFileNameWithoutExtension(item.File) + "-";
        return zip.Entries.Where(e => e.FullName.StartsWith(prefix,StringComparison.Ordinal))
            .Select(e => e.FullName).Order().ToList();
    }

    internal List<VisibleMessage> VersionMessages(string name, string expectedId)
    {
        if (!name.StartsWith("conversation-versions/",StringComparison.Ordinal) || !PayloadName.IsMatch(name))
            throw new InvalidDataException("Ungültige Versionskennung.");
        using var doc = ReadJson(name, long.MaxValue);
        if (doc.RootElement.GetPropertyOrDefault("id").GetStringOrNull() != expectedId)
            throw new InvalidDataException("Altversion gehört zu einem anderen Chat.");
        return VisibleConversation.Extract(doc.RootElement);
    }
    internal static bool IsTrash(ArchiveEntry e) => e.Category is "papierkorb" or "loeschung-ausstehend";
    public List<ArchiveEntry> Snapshot() => chats.Values.OrderByDescending(c => c.Created).ThenBy(c => c.Title).ToList();
    public string OriginalJson(ArchiveEntry item)
    {
        using var reader = new StreamReader(zip.GetEntry("conversations/" + item.File)!.Open(), Encoding.UTF8);
        return reader.ReadToEnd();
    }
    public List<VisibleMessage> Messages(ArchiveEntry item)
    {
        using var doc = ReadJson("conversations/" + item.File, long.MaxValue);
        return VisibleConversation.Extract(doc.RootElement);
    }
    public Task<List<ArchiveEntry>> SearchAsync(IEnumerable<ArchiveEntry> entries, string query, CancellationToken token)
        => ArchiveSearch.Find(entries, query, item =>
        {
            var index = zip.GetEntry("conversations/" + Path.ChangeExtension(item.File, "search"));
            return index == null ? null : new StreamReader(index.Open(),Encoding.UTF8);
        }, Messages, token);
}
