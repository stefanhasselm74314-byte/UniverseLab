using System.Security.Cryptography;
using System.Text;

namespace UniverseLab.ChatArchiv.Win11;

internal static class SourceContribution
{
    internal static string Role(VisibleMessage message) => message.Role == "user" ? "Nutzer" : "Assistent";

    internal static string Citation(ArchiveEntry chat, VisibleMessage message, int index, int count)
    {
        string digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(message.Body))).ToLowerInvariant();
        return $"Chat: {chat.Title}\nChat-ID: {chat.Id}\nBeitrag: {index + 1} von {count}\nRolle: {Role(message)}\n"
            + $"SHA-256 (Beitragstext, UTF-8): {digest}\n\n{message.Body}";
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
