using System.Net;
using System.Text;

namespace UniverseLab.ChatArchiv.Win11;

internal sealed record ComparisonReport(ChatChange Chat, string BaselinePath, string CurrentPath, MessageComparison Diff)
{
    internal ArchiveEntry Entry => (Chat.After ?? Chat.Before)!;

    internal void Save(string destination)
    {
        string path = Path.GetFullPath(destination);
        if (!new[]{".html",".htm"}.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
            throw new IOException("Bitte verwende die Dateiendung .html oder .htm.");
        if (new[]{BaselinePath,CurrentPath}.Any(p=>StringComparer.OrdinalIgnoreCase.Equals(Path.GetFullPath(p),path)))
            throw new IOException("Bitte wähle für den Bericht eine andere Datei als die Sicherungen.");
        string temporary = Path.Combine(Path.GetDirectoryName(path)!, $".chatarchiv-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            using (var writer = new StreamWriter(stream,new UTF8Encoding(false,true)))
                Write(writer);
            File.Move(temporary,path,true);
        }
        finally { File.Delete(temporary); }
    }

    private void Write(TextWriter writer)
    {
        string Esc(string text) => WebUtility.HtmlEncode(text);
        writer.WriteLine("""
            <!DOCTYPE html>
            <html lang="de"><head><meta charset="utf-8"/><meta name="viewport" content="width=device-width, initial-scale=1"/>
            """);
        writer.WriteLine($"<title>Chatvergleich · {Esc(Entry.Title)}</title>");
        writer.WriteLine("""
            <style>
            * { box-sizing:border-box } body { max-width:76rem; margin:2rem auto; padding:0 1rem; color:#162332; font:1rem/1.5 system-ui,sans-serif; overflow-wrap:anywhere }
            h1,h2,h3,h4 { line-height:1.2 } h2 { border-top:2px solid #536a7b; padding-top:.7rem }
            .sides { display:grid; grid-template-columns:repeat(2,minmax(0,1fr)); gap:1.5rem }
            .body { white-space:pre-wrap } h4 { margin-bottom:.4rem } .body { margin-top:0 }
            dt { font-weight:600 } dd { margin:0 0 .45rem } @media(max-width:45rem) { .sides { grid-template-columns:1fr } }
            @page { size:A4; margin:16mm } @media print { body { margin:0; max-width:none; padding:0; font:10pt/1.4 sans-serif } .sides { display:block } h1,h2,h3,h4 { break-after:avoid } }
            </style></head><body>
            """);
        writer.WriteLine($"<h1>Beitragsvergleich · {Esc(Entry.Title)}</h1><dl><dt>Chat-ID</dt><dd>{Esc(Entry.Id)}</dd>");
        void Source(string label,string source,ArchiveEntry? chat,int count)
        {
            string item = chat == null ? "Chat fehlt in dieser Sicherung" : $"{Esc(chat.Title)} · sichtbare Beiträge: {count}";
            writer.WriteLine($"<dt>{label}</dt><dd>{Esc(Path.GetFileName(source))} · {item}</dd>");
            if (chat != null) writer.WriteLine($"<dt>SHA-256 der Gesprächsdatei ({label})</dt><dd>{Esc(chat.Digest)}</dd>");
        }
        Source("Vorher",BaselinePath,Chat.Before,Diff.Before.Count);
        Source("Jetzt",CurrentPath,Chat.After,Diff.After.Count);
        writer.WriteLine($"</dl><p>{Esc(Chat.Description)}</p>");
        if (Diff.Coarse) writer.WriteLine("<p><strong>Grobvergleich.</strong> Der dargestellte Bereich kann auch unveränderte Beiträge enthalten.</p>");
        if (Diff.Sections.Count == 0) writer.WriteLine("<p>Reihenfolge, Rollen und Texte der sichtbaren Beiträge stimmen überein.</p>");
        void Side(string label,IReadOnlyList<VisibleMessage> messages,int start,int count)
        {
            writer.WriteLine($"<div><h3>{label}</h3>");
            if (count==0) writer.WriteLine("<p>Kein Beitrag an dieser Stelle.</p>");
            for (int i=start; i<start+count; i++)
            {
                var message=messages[i];
                writer.Write($"<h4>Beitrag {i+1} · {SourceContribution.Role(message)}</h4><p class=\"body\">");
                WebUtility.HtmlEncode(message.Body,writer);
                writer.WriteLine("</p>");
            }
            writer.WriteLine("</div>");
        }
        for (int i=0; i<Diff.Sections.Count; i++)
        {
            var part=Diff.Sections[i];
            writer.WriteLine($"<section><h2>Abschnitt {i+1} von {Diff.Sections.Count}</h2><div class=\"sides\">");
            Side("Vorher",Diff.Before,part.BeforeStart,part.BeforeCount);
            Side("Jetzt",Diff.After,part.AfterStart,part.AfterCount);
            writer.WriteLine("</div></section>");
        }
        writer.WriteLine("</body></html>");
    }
}
