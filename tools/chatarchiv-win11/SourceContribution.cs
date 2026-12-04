using System.Security.Cryptography;
using System.Text;

namespace UniverseLab.ChatArchiv.Win11;

internal static class SourceContribution
{
    internal static string Role(VisibleMessage message) => message.Role == "user" ? "Nutzer" : "Assistent";

    internal static string Citation(ArchiveEntry chat, VisibleMessage message, int index, int count)
    {
        string digest = TextHash(message.Body);
        return $"Chat: {chat.Title}\nChat-ID: {chat.Id}\nBeitrag: {index + 1} von {count}\nRolle: {Role(message)}\n"
            + $"SHA-256 (Beitragstext, UTF-8): {digest}\n\n{message.Body}";
    }

    private static readonly UTF8Encoding FileEncoding = new(false,true);

    internal static async Task SaveAsync(string destination,string citation,CancellationToken cancel)
    {
        string path = Path.GetFullPath(destination);
        string temporary = Path.Combine(Path.GetDirectoryName(path)!, $".chatarchiv-{Guid.NewGuid():N}.tmp");
        try
        {
            await File.WriteAllTextAsync(temporary,citation,FileEncoding,cancel).ConfigureAwait(false);
            cancel.ThrowIfCancellationRequested();
            File.Move(temporary,path,true);
        }
        finally { File.Delete(temporary); }
    }

    internal static async Task<string> ReadAsync(string path,CancellationToken cancel)
    {
        using var stream = File.OpenRead(path);
        using var reader = new StreamReader(stream,FileEncoding,detectEncodingFromByteOrderMarks:false);
        string text = await reader.ReadToEndAsync(cancel).ConfigureAwait(false);
        return text.StartsWith('\uFEFF') ? text[1..] : text;
    }

    internal static string TextHash(string body) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body))).ToLowerInvariant();

    internal sealed record Reference(string ChatId, int Number, string Role, string Digest, string Body);
    internal sealed record Verification(int Index, string Status, string? Original = null);

    internal static Reference Parse(string text)
    {
        const string invalid = "Kein vollständiger ChatArchiv-Beleg. Erwartet werden Quellenangaben, SHA-256 und Beitragstext.";
        int cursor = 0;
        string Line()
        {
            int end = text.IndexOf('\n',cursor);
            if (end < 0) throw new FormatException(invalid);
            var line = text[cursor..end].TrimEnd('\r');
            cursor = end + 1;
            return line;
        }
        string Field(string line,string prefix) => line.StartsWith(prefix,StringComparison.Ordinal)
            ? line[prefix.Length..] : throw new FormatException(invalid);

        Field(Line(),"Chat: ");
        string row = Line();
        while (!row.StartsWith("Chat-ID: ",StringComparison.Ordinal)) row = Line(); // Older copies can have multiline titles.
        string id = Field(row,"Chat-ID: ");
        string[] position = Field(Line(),"Beitrag: ").Split(" von ",StringSplitOptions.None);
        if (id.Length == 0 || position.Length != 2 || !int.TryParse(position[0],out int number) ||
            !int.TryParse(position[1],out int count) || number < 1 || count < number) throw new FormatException(invalid);
        string role = Field(Line(),"Rolle: ") switch {
            "Nutzer" => "user", "Assistent" => "assistant", _ => throw new FormatException(invalid)
        };
        string digest = Field(Line(),"SHA-256 (Beitragstext, UTF-8): ");
        if (digest.Length != 64 || !digest.All(char.IsAsciiHexDigit) || Line().Length != 0)
            throw new FormatException(invalid);
        return new(id,number,role,digest.ToLowerInvariant(),text[cursor..]);
    }

    internal static Verification Verify(IArchiveReader store,Reference reference,CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        var chat = store.Snapshot().FirstOrDefault(c => c.Id == reference.ChatId);
        if (chat == null) return new(-1,"Die Chat-ID fehlt im geöffneten Archiv.");
        return VerifyMessages(store.Messages(chat),reference,cancel);
    }

    private static Verification VerifyMessages(List<VisibleMessage> messages,Reference reference,CancellationToken cancel)
    {
        bool Matches(int i) => messages[i].Role == reference.Role && TextHash(messages[i].Body) == reference.Digest;
        int originalIndex = reference.Number-1;
        int found = -1;
        if (originalIndex < messages.Count && Matches(originalIndex)) found = originalIndex;
        else
        {
            for (int i = 0; i < messages.Count; i++)
            {
                cancel.ThrowIfCancellationRequested();
                if (i == originalIndex || !Matches(i)) continue;
                if (found >= 0) return new(-1,"Der Beitrag wurde verschoben und kommt mehrfach identisch vor. Die Zuordnung ist mehrdeutig.");
                found = i;
            }
        }
        if (found < 0) return new(-1,"Kein sichtbarer Beitrag dieses Chats stimmt in Rolle und SHA-256 mit dem Beleg überein.");
        string body = messages[found].Body;
        bool exact = body == reference.Body;
        if (!exact && Display(body) != Display(reference.Body))
            return new(-1,"Der kopierte Belegtext weicht vom geprüften Original ab.");
        string status = found == originalIndex ? $"Beitrag {found+1} an der angegebenen Position gefunden."
            : $"Beitrag eindeutig wiedergefunden · früher {reference.Number}, jetzt {found+1}.";
        return new(found,status + (exact ? " Belegtext und SHA-256 stimmen überein."
            : " SHA-256 des Originals stimmt. Im kopierten Text unterscheiden sich nur die Zeilenenden."), body);
    }

    internal sealed record FileResult(string Path,string Status,int Index=-1,string? ChatId=null,string? Role=null,string? Digest=null);

    internal static async Task<List<FileResult>> VerifyFiles(IArchiveReader store,string[] files,
        CancellationToken cancel,IProgress<int>? progress=null)
    {
        var chats = store.Snapshot().ToDictionary(c=>c.Id,StringComparer.Ordinal);
        List<FileResult> results = [];
        string? lastId = null;
        List<VisibleMessage> messages = [];
        foreach (string path in files)
        {
            cancel.ThrowIfCancellationRequested();
            try
            {
                var reference = Parse(await ReadAsync(path,cancel).ConfigureAwait(false));
                if (!chats.TryGetValue(reference.ChatId,out var chat))
                    results.Add(new(path,"Die Chat-ID fehlt im geöffneten Archiv.",
                        ChatId:reference.ChatId, Role:reference.Role, Digest:reference.Digest));
                else
                {
                    if (lastId != chat.Id)
                    {
                        messages = store.Messages(chat);
                        lastId = chat.Id;
                    }
                    var verified = VerifyMessages(messages,reference,cancel);
                    results.Add(new(path,verified.Status,verified.Index,chat.Id,reference.Role,reference.Digest));
                }
            }
            catch (DecoderFallbackException) { results.Add(new(path,"Die Belegdatei enthält ungültiges UTF-8.")); }
            catch (Exception error) when (error is IOException or FormatException or UnauthorizedAccessException
                or System.Text.Json.JsonException or InvalidDataException)
            { results.Add(new(path,error.Message)); }
            if (results.Count==files.Length || results.Count%10==0) progress?.Report(results.Count);
        }
        return results;
    }

    private static string Display(string body) => body.Replace("\r\n","\n").Replace('\r','\n');

    internal static (string Text,int Start,int Length) Render(IReadOnlyList<VisibleMessage> messages,
        ArchiveSearch.Passage hit, bool context)
    {
        var current = messages[hit.Index];
        int offset = hit.Start;
        for (int i = 1; i < hit.Start; i++)
            if (current.Body[i-1] == '\r' && current.Body[i] == '\n') offset--;
        int length = Display(current.Body.Substring(hit.Start,hit.Length)).Length;
        if (!context) return (Display(current.Body),offset,length);

        var text = new StringBuilder();
        for (int i = Math.Max(0,hit.Index-1); i <= Math.Min(messages.Count-1,hit.Index+1); i++)
        {
            if (text.Length != 0) text.Append("\n\n");
            string label = i == hit.Index ? "Fundstelle" : i < hit.Index ? "Davor" : "Danach";
            text.Append($"{label} · Beitrag {i+1} · {Role(messages[i])}\n");
            if (i == hit.Index) offset += text.Length;
            text.Append(Display(messages[i].Body));
        }
        return (text.ToString(),offset,length);
    }
}
