using System.IO.Compression;
using System.Text.Json;

namespace UniverseLab.ChatArchiv.Win11;

internal static class SmokeTests
{
    public static int Run()
    {
        var root = Path.Combine(Path.GetTempPath(), "UniverseLab-Win11-Smoke-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            Execute(root).GetAwaiter().GetResult();
            Console.WriteLine("PASS: import, duplicate, active branch, hidden assistant content, search, handoff, backup");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine("FAIL: " + exception);
            return 1;
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static async Task Execute(string root)
    {
        string export = Path.Combine(root, "conversations-000.json");
        const string json = """
            [
              {"id":"chat-123","title":"UniverseLab Test","create_time":1711111111,"update_time":1711112222,
                "current_node":"hidden","mapping":{
                  "first":{"parent":null,"message":{"author":{"role":"user"},
                    "content":{"content_type":"text","parts":["Bitte prüfe den Blocker: Not released, nächster Schritt ist der dimensionslose Rangtest."]}}},
                  "second":{"parent":"first","message":{"author":{"role":"assistant"},"recipient":"all",
                    "content":{"content_type":"text","parts":["[OFFEN] Die Nullmode ist noch nicht validiert."]}}},
                  "hidden":{"parent":"second","message":{"author":{"role":"assistant"},
                    "metadata":{"channel":"analysis"},"content":{"content_type":"text","parts":["Nicht sichtbare interne Notiz"]}}}
                }
              }
            ]
            """;
        await File.WriteAllTextAsync(export, json);
        TestFullBackup(root,json);
        var longChat=new LongChat();
        Assert(ResearchScanner.Scan(longChat,longChat.Snapshot()).Count==0,"quick scan depth");
        Assert(ResearchScanner.Scan(longChat,longChat.Snapshot(),full:true).Single().Number==1,"full scan first of 351");
        var store = new ArchiveStore(Path.Combine(root, "private"));
        var longSummary = ProjectAtlas.Scan(longChat, default).Chats.Single();
        Assert(longSummary.Passages.Any(q => q.Number == 1 && q.Label == "Aussage zum Prüfstand"), "atlas first of 351");
        var first = await store.ImportAsync([export]);
        Assert(first.Added == 1 && store.Count == 1, "first import");
        Assert(store.Snapshot().Single().Category == "projekt", "category");
        var again = await store.ImportAsync([export]);
        Assert(again.Unchanged == 1 && store.Count == 1, "duplicate");
        var entry = store.Snapshot().Single();
        var messages = store.Messages(entry);
        Assert(messages.Count == 2 && messages[0].Role == "user", "active branch");
        Assert(messages.All(m => !m.Body.Contains("Nicht sichtbare", StringComparison.Ordinal)), "hidden content");
        var atlas = ProjectAtlas.Scan(store, default);
        var summary = atlas.Chats.Single();
        Assert(summary.Topics.SequenceEqual(new[]{"UniverseLab"}) && !summary.Manual && atlas.Skipped == 0,"atlas automatic title");
        Assert(summary.Passages.All(p => p.Matches(messages)) && summary.Passages.Any(p => p.Number == 2), "atlas original visible messages");
        Assert(!summary.Passages[0].Matches([new VisibleMessage("user","Veränderte Fassung",0)]),"reject stale source");
        string longLine = new string('x', 125000) + " Korrektur: Für die Küche angepasst.";
        var longMessages = new List<VisibleMessage>{ new("user",longLine,0), new("assistant","Die Kamera wurde nicht getestet.",0) };
        var corrections = ProjectAtlas.Summarize(entry,longMessages,null,default);
        Assert(corrections.Passages.Any(p => p.Label=="Korrekturhinweis" && p.Text.Contains("Korrektur:") && p.Matches(longMessages)), "late verbatim source");
        Assert(corrections.Passages.All(p => p.Label!="Berichtetes Ergebnis"), "negated result");
        var results = await store.SearchAsync(store.Snapshot(), "Nullmode", CancellationToken.None);
        Assert(results.Count == 1, "full text search");
        var findings = ResearchScanner.Scan(store, store.Snapshot());
        Assert(findings.Count > 0, "research findings");
        Assert(ResearchScanner.Handoff(findings).Contains("[HEURISTISCH]", StringComparison.Ordinal), "handoff");
        string backup = Path.Combine(root, "backup.zip");
        await store.BackupAsync(backup, null, CancellationToken.None);
        using (var zip = ZipFile.OpenRead(backup))
        {
            Assert(zip.GetEntry("conversations-000.json") != null, "backup conversations");
            Assert(zip.GetEntry("chatarchiv_manifest.json") != null, "backup manifest");
        }
        var restored = new ArchiveStore(Path.Combine(root, "restored"));
        var restoration = await restored.ImportAsync([backup]);
        Assert(restoration.Added == 1 && restored.Count == 1, "restore from backup");
    }

    private static void TestFullBackup(string root, string source)
    {
        using var doc = JsonDocument.Parse(source);
        string raw=doc.RootElement[0].GetRawText();
        string Sha(string value) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
        string stem=Sha("chat-123"), old=raw.Replace("UniverseLab Test","Frühere Fassung");
        string trashRaw=raw.Replace("chat-123","trash"), trashStem=Sha("trash");
        var payload=new Dictionary<string,string> {
            ["index.json"]=JsonSerializer.Serialize(new[] {
                new {id="chat-123",title="Lokal umbenannt",file=stem+".json",category="projekt",digest=Sha(raw)},
                new {id="trash",title="Papierkorb",file=trashStem+".json",category="papierkorb",digest=Sha(trashRaw)}
            }),
            ["conversations/"+stem+".json"]=raw, ["conversations/"+trashStem+".json"]=trashRaw,
            ["conversation-versions/"+stem+"-"+Sha(old)+".json"]=old,
            ["research-register.json"]=JsonSerializer.Serialize(new {format="universelab-research-register",version=1,
                project_tags=new Dictionary<string,string[]> { ["chat-123"]=["Materialatlas", "Prüfstand"] },
                entries=new[]{new {chat_id="chat-123",message_number=2,stage="HPVS",state="Offen",note="Nachsehen",excerpt="Nullmode"}}})
        };
        string Write(string filename, bool corrupt) {
            var path=Path.Combine(root,filename);
            using var zip=ZipFile.Open(path,ZipArchiveMode.Create);
            void Add(string name,string text) {using var sink=zip.CreateEntry(name).Open(); sink.Write(System.Text.Encoding.UTF8.GetBytes(text));}
            foreach(var pair in payload) Add(pair.Key,pair.Value);
            Add("manifest.json",JsonSerializer.Serialize(new {format="universelab-chatarchiv-full",version=1,
                active=1,trash=1,historical_versions=1,missing_search_indexes=2,
                files=payload.Select(e=>new {path=e.Key,bytes=System.Text.Encoding.UTF8.GetByteCount(e.Value),sha256=corrupt?"0":Sha(e.Value)})}));
            return path;
        }
        using var archive=AndroidFullBackup.Open(Write("full.zip",false),default);
        var entry=archive.Snapshot().Single(e=>e.Category=="projekt");
        Assert(archive.Count==2 && entry.Title=="Lokal umbenannt" && archive.Versions==1,"full backup inventory");
        var atlas = ProjectAtlas.Scan(archive, default);
        Assert(atlas.Chats.Single().Manual && atlas.Chats[0].Topics.SequenceEqual(new[]{"Materialatlas","Prüfstand"}),"Android topic override and trash exclusion");
        Assert(atlas.Chats[0].Passages.All(p => p.Matches(archive.Messages(entry))),"Android source passages");
        Assert(archive.OriginalJson(entry)==raw && archive.Messages(entry).Count==2,"original main version");
        Assert(archive.SearchAsync([entry],"Nullmode",default).Result.Count==1,"search without optional index");
        Assert(archive.Register.Single().Number==2 && archive.Register.Single().Stage=="HPVS","Android register");
        Assert(archive.VersionMessages(archive.HistoricalVersions(entry).Single(),entry.Id).Count==2,"old version");
        try { using var bad=AndroidFullBackup.Open(Write("corrupt.zip",true),default); }
        catch(InvalidDataException) { return; }
        throw new Exception("Corrupt full backup accepted");
    }

    private sealed class LongChat : IArchiveReader
    {
        public int Count => 1;
        public List<ArchiveEntry> Snapshot() => [new ArchiveEntry {Id="long", Title="Langtest", Category="projekt"}];
        public List<VisibleMessage> Messages(ArchiveEntry e) => [new("user","[OFFEN] Alte Forschungsfrage zur Normierung.",1), ..Enumerable.Repeat(new VisibleMessage("user","Gelesen.",0),350)];
        public string OriginalJson(ArchiveEntry e) => throw new NotSupportedException();
        public Task<List<ArchiveEntry>> SearchAsync(IEnumerable<ArchiveEntry> e, string q,CancellationToken t) => throw new NotSupportedException();
    }

    private static void Assert(bool condition, string name)
    {
        if (!condition) throw new Exception("Smoke test failed: " + name);
    }
}
