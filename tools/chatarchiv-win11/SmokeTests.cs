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
        TestComparison(root);
        string profile = Path.Combine(root,"recent");
        var firstRun = new ArchiveStore(profile);
        Assert(firstRun.ReadRecentBackup() == null,"empty backup history");
        string valid = Path.Combine(root,"full.zip");
        await firstRun.RememberBackupAsync(valid);
        var restarted = new ArchiveStore(profile);
        Assert(restarted.ReadRecentBackup() == valid,"recent backup after restart");
        using (var reopened = AndroidFullBackup.Open(restarted.ReadRecentBackup()!,default))
            Assert(reopened.Count == 2,"reopened backup inventory");
        string alternate = Path.Combine(root,"Verschoben ä.zip");
        File.Move(valid,alternate);
        Assert(!File.Exists(restarted.ReadRecentBackup()),"missing remembered file");
        using (var relocated = AndroidFullBackup.Open(alternate,default))
            await restarted.RememberBackupAsync(alternate);
        Assert(new ArchiveStore(profile).ReadRecentBackup() == alternate,"new location persisted");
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
        await TestQueryForms(store,entry);
        var locations = ArchiveSearch.Locate("titel:Test \"Die Nullmode\" Nullmode",entry.Title,messages);
        Assert(locations.Title && locations.Passages.Count == 1 && locations.Passages[0].Index == 1,"title and original contribution");
        var location = locations.Passages[0];
        Assert(messages[1].Body.Substring(location.Start,location.Length)=="Die Nullmode","earliest quote match");
        Assert(ArchiveSearch.Locate("titel:Nullmode","Nullmode",messages).Passages.Count==0,"title-only skips body");
        string late = new string('x',2_000_010)+" Ziel";
        var lateHit = ArchiveSearch.Locate("Ziel","Andere",[new("user",late,0)]).Passages.Single();
        Assert(lateHit.Start==late.Length-4,"seek beyond whole-chat display limit");
        await TestCitationFile(root,store,entry);
        TestSources();
        await TestBatch(root,store,entry);
        TestVerification(store,entry);
        await TestSearchRankingAndBoundaries();
        // Simulate older/damaged index sets while keeping the original chat available.
        var indexFile = Directory.GetFiles(Path.Combine(root,"private","conversations"),"*.search").Single();
        File.Delete(indexFile);
        await TestQueryForms(store,entry);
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

    private static void TestComparison(string root)
    {
        string first = Path.Combine(root,"Bestand-A.zip"), second = Path.Combine(root,"Bestand-B.zip");
        WriteInventoryFixture(first);
        WriteInventoryFixture(second, revised:true);
        using var a = AndroidFullBackup.Open(first,default);
        using var b = AndroidFullBackup.Open(second,default);
        var same = BackupComparison.Compare(a,a,default);
        Assert(same.Changes.Count==0 && same.Unchanged==511,"identical backup");
        var diff = BackupComparison.Compare(a,b,default);
        Assert(diff.Added==1 && diff.Missing==1 && diff.Changed==4 && diff.Unchanged==506,"equal totals with changed identities");
        string Reason(int i) => diff.Changes.Single(c => (c.After??c.Before)!.Id==$"fixture-{i}").Description;
        Assert(Reason(0)=="Zuordnung geändert · Archivtitel geändert" && Reason(1)=="Gesprächs-JSON geändert","separate index and file differences");
        Assert(Reason(2)=="In den Papierkorb verschoben" && Reason(509)=="Aus dem Papierkorb zurückgeholt","category transitions");
        Assert(Reason(510)=="Fehlt im geöffneten Backup" && Reason(511)=="Hinzugekommen","direction");
        TestInventoryCsv(root,a,b,diff,same);
        var change = diff.Changes.Single(c=>c.After?.Id=="fixture-1");
        var visible = MessageComparison.Compare(a.Messages(change.Before!),b.Messages(change.After!));
        Assert(visible.BeforeSpan==1 && visible.AfterSpan==1 && visible.After[0].Body=="Geänderter Beitrag","changed visible text in verified archives");
        VisibleMessage x = new("user","A",0), y = new("assistant","B",0), z = new("user","C",0);
        var inserted = MessageComparison.Compare([x,z],[x,y,z]);
        Assert(inserted.Prefix==1 && inserted.Suffix==1 && inserted.BeforeSpan==0 && inserted.AfterSpan==1,"insert in middle");
        var removed = MessageComparison.Compare([x,y,z],[x,z]);
        Assert(removed.BeforeSpan==1 && removed.AfterSpan==0 && removed.Suffix==1,"remove in middle");
        var repeated = MessageComparison.Compare([x,x],[x]);
        Assert(repeated.Prefix==1 && repeated.Suffix==0 && repeated.BeforeSpan==1,"repeated contribution without overlap");
        Assert(MessageComparison.Compare([x],[x with { Created=1 }]).AfterSpan==0,"metadata only");
        Assert(MessageComparison.Compare([x],[x with { Role="assistant" }]).AfterSpan==1,"role change");
        Assert(MessageComparison.Compare([],[]).BeforeSpan==0,"empty chat");
        var longChat = Enumerable.Range(0,8000).Select(i=>x with { Body=i.ToString() }).ToArray();
        var updated = (VisibleMessage[])longChat.Clone();
        updated[2]=y; updated[^3]=z;
        var far = MessageComparison.Compare(longChat,updated);
        Assert(far.Sections.SequenceEqual(new[]{new ChangeSection(2,1,2,1),new ChangeSection(7997,1,7997,1)}),"two distant edits in long chat");
        var coarse = MessageComparison.Compare(Enumerable.Repeat(x,300).ToArray(),Enumerable.Repeat(y,300).ToArray());
        Assert(coarse.Coarse && coarse.Sections.Single()==new ChangeSection(0,300,0,300),"bounded coarse view");
        TestSectionAlignment();
        TestHtmlReport(root);
        var reversed = BackupComparison.Compare(b,a,default);
        Assert(reversed.Changes.Any(c=>c.After?.Id=="fixture-510" && c.Before==null),"reverse direction");
    }

    private static void TestInventoryCsv(string root,AndroidFullBackup a,AndroidFullBackup b,BackupComparison diff,BackupComparison same)
    {
        string path = Path.Combine(root,"Bestandsvergleich.csv");
        diff.SaveCsvAsync(path,a.FilePath,b.FilePath).GetAwaiter().GetResult();
        var rows = new List<string[]>();
        using (var parser = new Microsoft.VisualBasic.FileIO.TextFieldParser(path))
        {
            parser.SetDelimiters(";");
            while (!parser.EndOfData) rows.Add(parser.ReadFields()!);
        }
        Assert(rows.Count==7 && rows.All(r=>r.Length==11),"one CSV row per affected chat");
        var byId = rows.Skip(1).ToDictionary(r=>r[4]);
        Assert(byId["fixture-0"][2]=="Geändert" && byId["fixture-0"][6]=="Umbenannt" &&
            byId["fixture-0"][7]=="UniverseLab" && byId["fixture-0"][8]=="Weitere Chats","combined changes in one CSV row");
        Assert(byId["fixture-1"][9]!=byId["fixture-1"][10] && byId["fixture-1"][9].Length==64,"verified record hashes");
        Assert(byId["fixture-510"][2]=="Fehlt" && byId["fixture-510"][10]=="" &&
            byId["fixture-511"][2]=="Hinzugekommen" && byId["fixture-511"][9]=="","missing-side CSV fields");
        Assert(rows[1][0]==Path.GetFileName(a.FilePath) && rows[1][1]==Path.GetFileName(b.FilePath) &&
            !File.ReadAllText(path).Contains("Geänderter Beitrag"),"source direction and metadata only");
        same.SaveCsvAsync(path,a.FilePath,a.FilePath).GetAwaiter().GetResult();
        Assert(File.ReadAllText(path).Contains("511 unveränderte Chats"),"identical backup CSV");
        try { same.SaveCsvAsync(a.FilePath,a.FilePath,b.FilePath).GetAwaiter().GetResult(); throw new Exception("ZIP target accepted"); }
        catch (IOException) { }
    }

    private static void TestHtmlReport(string root)
    {
        var before = new ArchiveEntry { Id="a&b",Title="Alt",Digest=new string('a',64) };
        var after = new ArchiveEntry { Id="a&b",Title="Neu <X>",Digest=new string('b',64) };
        VisibleMessage first = new("user","<script>alert(1)</script> & Ω",0);
        VisibleMessage anchor = new("assistant","Gleicher privater Mittelteil",0);
        VisibleMessage last = new("user","  Alt\n🪐",0);
        var diff = MessageComparison.Compare([first,anchor,last],
            [first with { Body="Ersatz" },anchor,last with { Body="Δτ < 1" }]);
        var oldPath = Path.Combine(root,"a.zip");
        var newPath = Path.Combine(root,"b.zip");
        var report = new ComparisonReport(new(before,after,"Geändert"),oldPath,newPath,diff);
        string file = Path.Combine(root,"Änderungen.html");
        report.Save(file);
        var doc = System.Xml.Linq.XDocument.Load(file,System.Xml.Linq.LoadOptions.PreserveWhitespace);
        var bodies=doc.Descendants("p").Where(p=>(string?)p.Attribute("class")=="body").Select(p=>p.Value);
        Assert(bodies.SequenceEqual(new[]{first.Body,"Ersatz",last.Body,"Δτ < 1"}),"HTML exports both sections with exact text");
        Assert(doc.Descendants("section").Count()==2 && !doc.Descendants("script").Any() &&
            doc.Descendants("h4").Last().Value=="Beitrag 3 · Nutzer","HTML numbering and escaped text");
        Assert(doc.Descendants("dd").First().Value=="a&b" && !File.ReadAllText(file).Contains(root),"source identity without local paths");
        (report with { Diff=MessageComparison.Compare([anchor],[anchor]) }).Save(file);
        Assert(File.ReadAllText(file).Contains("stimmen überein") && !File.ReadAllText(file).Contains(anchor.Body),"unchanged report");
        (report with { Diff=diff with { Coarse=true } }).Save(file);
        Assert(File.ReadAllText(file).Contains("Grobvergleich"),"coarse report label");
        try { report.Save(oldPath); throw new Exception("ZIP target accepted"); } catch (IOException) { }
    }

    private static void TestSectionAlignment()
    {
        var random = new Random(1600);
        VisibleMessage[] Sample() => Enumerable.Range(0,random.Next(15))
            .Select(_=>new VisibleMessage("user",random.Next(4).ToString(),0)).ToArray();
        for (int trial=0; trial<300; trial++)
        {
            var a=Sample(); var b=Sample(); var diff=MessageComparison.Compare(a,b);
            var lcs=new int[a.Length+1,b.Length+1];
            for(int i=1;i<=a.Length;i++)
                for(int j=1;j<=b.Length;j++)
                    lcs[i,j]=a[i-1]==b[j-1] ? 1+lcs[i-1,j-1] : Math.Max(lcs[i-1,j],lcs[i,j-1]);
            int old=0,now=0,edits=0;
            foreach(var part in diff.Sections)
            {
                Assert(part.BeforeStart>=old && part.AfterStart>=now &&
                    a[old..part.BeforeStart].SequenceEqual(b[now..part.AfterStart]),"monotone matching gap");
                old=part.BeforeStart+part.BeforeCount;
                now=part.AfterStart+part.AfterCount;
                edits+=part.BeforeCount+part.AfterCount;
            }
            Assert(!diff.Coarse && a[old..].SequenceEqual(b[now..]) &&
                edits==a.Length+b.Length-2*lcs[a.Length,b.Length],"minimal alignment with repeated messages");
        }
    }

    internal static void WriteInventoryFixture(string path, bool revised = false)
    {
        using var zip = ZipFile.Open(path,ZipArchiveMode.Create);
        var files = new List<object>();
        var index = new List<object>();
        string Digest(byte[] bytes) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();
        void Add(string name, byte[] bytes)
        {
            using var entry = zip.CreateEntry(name).Open();
            entry.Write(bytes);
            files.Add(new {path=name, bytes=bytes.Length, sha256=Digest(bytes)});
        }
        for (int i = 0; i < 511; i++)
        {
            string id = $"fixture-{(revised && i == 510 ? 511 : i)}";
            string file = Digest(System.Text.Encoding.UTF8.GetBytes(id)) + ".json";
            string category = i switch { <68 => "projekt", <509 => "andere", 509 => "papierkorb", _ => "loeschung-ausstehend" };
            if (revised) category = i switch { 0 => "andere", 2 => "papierkorb", 509 => "projekt", _ => category };
            string title = $"Testgespräch {i}";
            var conversation = new {id, title, current_node="n", mapping=new {n=new {message=new {
                author=new {role="user"}, content=new {content_type="text",parts=new[]{revised && i==1 ? "Geänderter Beitrag" : "Testbeitrag"}}
            }}}};
            Add("conversations/"+file,JsonSerializer.SerializeToUtf8Bytes(conversation));
            index.Add(new {id,title=revised && i==0 ? "Umbenannt" : title,file,category});
        }
        Add("index.json",JsonSerializer.SerializeToUtf8Bytes(index));
        using var manifest = zip.CreateEntry("manifest.json").Open();
        JsonSerializer.Serialize(manifest,new {format="universelab-chatarchiv-full",version=1,active=509,trash=2,
            historical_versions=0,missing_search_indexes=511,files});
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
                active=1,trash=1,historical_versions=1,missing_search_indexes=payload.ContainsKey("conversations/"+stem+".search") ? 1 : 2,
                files=payload.Select(e=>new {path=e.Key,bytes=System.Text.Encoding.UTF8.GetByteCount(e.Value),sha256=corrupt?"0":Sha(e.Value)})}));
            return path;
        }
        using var archive=AndroidFullBackup.Open(Write("full.zip",false),default);
        var entry=archive.Snapshot().Single(e=>e.Category=="projekt");
        Assert(archive.ActiveCount==1 && archive.ProjectCount==1 && archive.OtherCount==0 && archive.TrashCount==1,"backup categories");
        Assert(archive.Count==2 && entry.Title=="Lokal umbenannt" && archive.Versions==1,"full backup inventory");
        var atlas = ProjectAtlas.Scan(archive, default);
        Assert(atlas.Chats.Single().Manual && atlas.Chats[0].Topics.SequenceEqual(new[]{"Materialatlas","Prüfstand"}),"Android topic override and trash exclusion");
        Assert(atlas.Chats[0].Passages.All(p => p.Matches(archive.Messages(entry))),"Android source passages");
        Assert(archive.OriginalJson(entry)==raw && archive.Messages(entry).Count==2,"original main version");
        Assert(archive.SearchAsync([entry],"Nullmode",default).Result.Count==1,"search without optional index");
        TestQueryForms(archive,entry).GetAwaiter().GetResult();
        TestBatch(root,archive,entry).GetAwaiter().GetResult();
        TestVerification(archive,entry);
        Assert(archive.Register.Single().Number==2 && archive.Register.Single().Stage=="HPVS","Android register");
        Assert(archive.VersionMessages(archive.HistoricalVersions(entry).Single(),entry.Id).Count==2,"old version");
        payload["conversations/"+stem+".search"] = string.Join("\n",archive.Messages(entry).Select(m=>m.Body)).ToLowerInvariant();
        using var indexed = AndroidFullBackup.Open(Write("full-index.zip",false),default);
        TestQueryForms(indexed,indexed.Snapshot().Single(e=>e.Id==entry.Id)).GetAwaiter().GetResult();
        try { using var bad=AndroidFullBackup.Open(Write("corrupt.zip",true),default); }
        catch(InvalidDataException) { return; }
        throw new Exception("Corrupt full backup accepted");
    }

    private static async Task TestQueryForms(IArchiveReader store, ArchiveEntry entry)
    {
        foreach (var (query,expected) in new (string,bool)[] {
            ("fehlwort NULLMODE",true), ("fehlwort ODER nullmode",true), ("„Die Nullmode“",true),
            ("\"Nullmode ist noch\"",true), ("\"Nullmode noch\"",false), ("Nullmod",false),
            ("titel:Nullmode",false), ("TiTeL:„"+entry.Title+"“",true),
            ("interne Notiz",false), ("titel:\"\"",false), ("",true) })
            Assert((await store.SearchAsync([entry],query,default)).Any()==expected,"search form: "+query);
    }

    private static async Task TestCitationFile(string root,IArchiveReader store,ArchiveEntry chat)
    {
        string file = Path.Combine(root,"Beleg mit Leerzeichen.txt");
        var messages = store.Messages(chat);
        string citation = SourceContribution.Citation(chat,messages[0],0,messages.Count);
        await File.WriteAllTextAsync(file,"alte Fassung");
        await SourceContribution.SaveAsync(file,citation,default);
        string text = await SourceContribution.ReadAsync(file,default);
        Assert(text==citation && SourceContribution.Verify(store,SourceContribution.Parse(text),default).Index==0,"file citation resolves");
        string unicode = "∇ Φ 🪐\r\n\nEnde  ";
        await SourceContribution.SaveAsync(file,unicode,default);
        Assert((await File.ReadAllBytesAsync(file)).SequenceEqual(System.Text.Encoding.UTF8.GetBytes(unicode)),"exact UTF-8 including whitespace");
        try { await SourceContribution.SaveAsync(file,"neu",new CancellationToken(true)); throw new Exception("cancelled save completed"); }
        catch (OperationCanceledException) { }
        Assert(await SourceContribution.ReadAsync(file,default)==unicode,"cancelled replacement preserves original");
        await File.WriteAllTextAsync(file,citation,new System.Text.UTF8Encoding(true));
        Assert(await SourceContribution.ReadAsync(file,default)==citation,"UTF-8 BOM accepted");
        await File.WriteAllBytesAsync(file,new byte[]{0xff,0xff});
        try { await SourceContribution.ReadAsync(file,default); throw new Exception("invalid UTF-8 accepted"); }
        catch (System.Text.DecoderFallbackException) { }
    }

    private static async Task TestBatch(string root,IArchiveReader store,ArchiveEntry chat)
    {
        var messages = store.Messages(chat);
        string text = SourceContribution.Citation(chat,messages[0],0,messages.Count);
        string[] paths = new[]{"defekt","ok","fehlt","geändert","zweiter"}.Select(n=>Path.Combine(root,n+".txt")).ToArray();
        await File.WriteAllBytesAsync(paths[0],new byte[]{0xff});
        await File.WriteAllTextAsync(paths[1],text);
        await File.WriteAllTextAsync(paths[3],text+"!");
        await File.WriteAllTextAsync(paths[4],SourceContribution.Citation(chat,messages[1],1,messages.Count));
        var results = await SourceContribution.VerifyFiles(store,paths,default);
        Assert(results.Select(r=>r.Path).SequenceEqual(paths),"one result for each selected file in order");
        Assert(results.Select(r=>r.Index).SequenceEqual(new[]{-1,0,-1,-1,1}),"mixed batch and continued checking");
        Assert(results[1].ChatId==chat.Id && results[1].Digest==SourceContribution.TextHash(messages[0].Body),"linked source identity");
        string report = Path.Combine(root,"Prüfbericht.csv");
        var stamp = new DateTimeOffset(2026,12,4,14,30,0,TimeSpan.FromHours(1));
        string archive = store is AndroidFullBackup ? "Android-Vollbackup" : "Windows-Arbeitsarchiv";
        string diagnostic = "Meldung; mit \"Zitat\"\r\nund Umlaut ä";
        var special = new SourceContribution.FileResult(Path.Combine(root,"=Probe;.txt"),diagnostic);
        await CitationReport.SaveAsync(report,[..results,special],stamp,archive);
        byte[] raw = await File.ReadAllBytesAsync(report);
        Assert(raw.Take(3).SequenceEqual(new byte[]{0xef,0xbb,0xbf}),"report UTF-8 BOM");
        using var parser = new Microsoft.VisualBasic.FileIO.TextFieldParser(report);
        parser.SetDelimiters(";");
        parser.TrimWhiteSpace = false;
        Assert(parser.ReadFields()!.Length==10,"report columns");
        foreach (var row in results)
        {
            var fields = parser.ReadFields()!;
            Assert(fields.Length==10 && fields[0]=="2026-12-04 14:30:00 +01:00" && fields[1]==archive
                && fields[2]==Path.GetFileName(row.Path) && fields[3]==row.Path
                && fields[4]==(row.Index>=0 ? "Bestätigt" : "Unbestätigt") && fields[5]==row.Status
                && fields[6]==(row.ChatId??"") && fields[7]==(row.Index>=0 ? (row.Index+1).ToString() : "")
                && fields[8]==(row.Role=="user" ? "Nutzer" : row.Role=="assistant" ? "Assistent" : "")
                && fields[9]==(row.Digest??""),"CSV round-trip");
        }
        var escaped = parser.ReadFields()!;
        Assert(escaped[2]=="'=Probe;.txt" && escaped[5]==diagnostic && parser.EndOfData,"CSV special characters");
        string filteredReport = Path.Combine(root,"Unbestätigt.csv");
        await CitationReport.SaveAsync(filteredReport,results,stamp,archive,onlyUnconfirmed:true);
        using var filtered = new Microsoft.VisualBasic.FileIO.TextFieldParser(filteredReport);
        filtered.SetDelimiters(";");
        filtered.ReadFields();
        foreach (int i in new[]{0,2,3})
        {
            var fields = filtered.ReadFields()!;
            Assert(fields[3]==paths[i] && fields[4]=="Unbestätigt","filtered report rows and order");
        }
        Assert(filtered.EndOfData,"filtered report excludes confirmed sources");
        try { await CitationReport.SaveAsync(paths[1],results,stamp,archive,onlyUnconfirmed:true); throw new Exception("report replaced source"); }
        catch (IOException) { Assert(await File.ReadAllTextAsync(paths[1])==text,"source remains intact"); }
        try { await SourceContribution.VerifyFiles(store,paths,new CancellationToken(true)); throw new Exception("cancelled batch completed"); }
        catch (OperationCanceledException) { }
    }

    private static void TestVerification(IArchiveReader store, ArchiveEntry entry)
    {
        var messages = store.Messages(entry);
        string citation = SourceContribution.Citation(entry,messages[1],1,messages.Count);
        var source = SourceContribution.Parse(citation);
        SourceContribution.Verification Check(SourceContribution.Reference r) => SourceContribution.Verify(store,r,default);
        Assert(Check(source).Index==1 && Check(source).Original==messages[1].Body,"verify existing original");
        Assert(Check(source with {Number=1}).Index==1,"relocated original");
        Assert(Check(source with {ChatId="absent"}).Index<0 && Check(source with {Digest=new string('a',64)}).Index<0,"absent source or wrong digest");
        Assert(Check(source with {Body=source.Body+" "}).Index<0 && Check(source with {Role="user"}).Index<0,"changed text or role rejected");
        try { SourceContribution.Parse("Text ohne Beleg"); throw new Exception("missing header accepted"); }
        catch (FormatException) { }
        var many = new LongChat();
        var other = many.Snapshot().Single();
        var repeated = SourceContribution.Parse(SourceContribution.Citation(other,many.Messages(other)[1],1,351));
        Assert(SourceContribution.Verify(many,repeated with {Number=1},default).Index<0,"ambiguous relocation rejected");
        Assert(SourceContribution.Verify(many,repeated,default).Index==1,"duplicate at referenced position");
        var crlf = SourceContribution.Parse(citation.Replace("\n","\r\n"));
        Assert(crlf.ChatId==source.ChatId && Check(crlf).Index==1,"Windows header line endings");
    }

    private static void TestSources()
    {
        List<VisibleMessage> messages = [new("user","🪐 Anfang",0),new("assistant","A\r\nZiel",0),new("user","Ende",0)];
        for (int i = 0; i < messages.Count; i++)
        {
            string word = new[]{"Anfang","Ziel","Ende"}[i];
            var hit = new ArchiveSearch.Passage(i,messages[i].Body.IndexOf(word,StringComparison.Ordinal),word.Length);
            var view = SourceContribution.Render(messages,hit,true);
            Assert(view.Text.Substring(view.Start,view.Length)==word,"correct context selection");
            Assert(view.Text.Contains("Davor ·")== (i>0) && view.Text.Contains("Danach ·")== (i+1<messages.Count),"context bounds");
        }
        var single = SourceContribution.Render([messages[1]],new(0,3,4),true);
        Assert(single.Text.Substring(single.Start,single.Length)=="Ziel" && !single.Text.Contains("Danach ·"),"single contribution");
        string citation = SourceContribution.Citation(new ArchiveEntry { Id="id", Title="Titel" },new("user","abc",0),0,1);
        Assert(citation.Contains("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad") && citation.EndsWith("\n\nabc"),"verifiable original text");
    }

    private static async Task TestSearchRankingAndBoundaries()
    {
        var a = new ArchiveEntry { Id="a", Title="Hyperzeit" };
        var b = new ArchiveEntry { Id="b", Title="Überblick" };
        var c = new ArchiveEntry { Id="c", Title="Hyperzeit" };
        var bodies = new Dictionary<string,string> { ["a"]="Hyperzeit Hyperzeit", ["b"]="Constraints", ["c"]="Constraints" };
        Task<List<ArchiveEntry>> Find(string query) => ArchiveSearch.Find([a,b,c],query,
            e=>new StringReader(bodies[e.Id]),e=>throw new Exception("unexpected fallback"),default);
        var ranked = await Find("Hyperzeit Constraints hyperzeit");
        Assert(ranked.Select(e=>e.Id).SequenceEqual(new[]{"c","a","b"}),"rank distinct terms, stable ties");
        foreach (int padding in new[]{16379,16380,16381,16382,16383,16384})
        {
            bodies["a"]=new string(' ',padding)+"Ärger Ende";
            Assert((await Find("„ärger ende“")).Single()==a,"phrase spans read boundary or EOF");
            bodies["a"]=new string(' ',padding)+"Ärger𐐀";
            Assert(!(await Find("Ärger")).Any(),"supplementary letter prevents false boundary");
        }
        bodies["a"]="x_Nullmode Nullmode\u0301";
        Assert(!(await Find("Nullmode")).Any(),"underscore and combining mark remain within word");
        try {
            await ArchiveSearch.Find([a],"Hyperzeit",e=>null,e=>[],new CancellationToken(true));
            throw new Exception("Cancelled search accepted");
        } catch (OperationCanceledException) { }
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
