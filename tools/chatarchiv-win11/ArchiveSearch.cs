using System.Globalization;
using System.Text;

namespace UniverseLab.ChatArchiv.Win11;

internal static class ArchiveSearch
{
    private sealed record Term(string Text, bool TitleOnly);

    private static List<Term> Parse(string query)
    {
        List<Term> terms = [];
        for (int i = 0; i < query.Length;)
        {
            if (char.IsWhiteSpace(query[i])) { i++; continue; }
            bool titleOnly = query.AsSpan(i).StartsWith("titel:", StringComparison.OrdinalIgnoreCase)
                || query.AsSpan(i).StartsWith("title:", StringComparison.OrdinalIgnoreCase);
            if (titleOnly) i += 6;
            if (i == query.Length) break;
            char close = query[i] switch { '"' => '"', '„' => '“', '“' => '”', '»' => '«', _ => '\0' };
            if (close != '\0') i++;
            int start = i;
            while (i < query.Length && (close != '\0' ? query[i] != close : !char.IsWhiteSpace(query[i]))) i++;
            string value = query[start..i].Trim();
            if (close != '\0' && i < query.Length) i++;
            if (value.Length == 0) continue;
            // An unquoted connector between operands is optional. Quoted "oder" remains searchable.
            if (!titleOnly && close == '\0' && terms.Count > 0 && !query.AsSpan(i).Trim().IsEmpty &&
                (value.Equals("oder",StringComparison.OrdinalIgnoreCase) || value.Equals("or",StringComparison.OrdinalIgnoreCase))) continue;
            if (value.Length > 256) throw new FormatException("Ein einzelner Suchbegriff darf höchstens 256 Zeichen umfassen.");
            if (!terms.Any(t => t.TitleOnly == titleOnly && t.Text.Equals(value,StringComparison.OrdinalIgnoreCase)))
                terms.Add(new(value,titleOnly));
            if (terms.Count > 64) throw new FormatException("Bitte höchstens 64 verschiedene Suchbegriffe verwenden.");
        }
        return terms;
    }

    private static bool WordAt(string text, int offset)
    {
        if (char.IsLowSurrogate(text[offset]) && offset > 0 && char.IsHighSurrogate(text[offset-1])) offset--;
        if (!Rune.TryGetRuneAt(text,offset,out var rune)) return false;
        return rune.Value == '_' || Rune.IsLetterOrDigit(rune) || Rune.GetUnicodeCategory(rune) is
            UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;
    }

    private static int FirstMatch(string text, string term, bool beginning, bool end)
    {
        int position = 0;
        while ((position = text.IndexOf(term,position,StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            int after = position + term.Length;
            bool leftKnown = beginning || position > 1 || (position == 1 && !char.IsLowSurrogate(text[0]));
            bool rightKnown = end || after < text.Length - 1 || (after == text.Length - 1 && !char.IsHighSurrogate(text[after]));
            if (leftKnown && rightKnown && (position == 0 || !WordAt(text,position-1)) && (after == text.Length || !WordAt(text,after)))
                return position;
            position++;
        }
        return -1;
    }

    private static bool Contains(string text,string term,bool beginning,bool end) =>
        FirstMatch(text,term,beginning,end) >= 0;

    internal sealed record Passage(int Index,int Start,int Length);

    internal static (bool Title,List<Passage> Passages) Locate(string query,string title,List<VisibleMessage> messages)
    {
        var terms = Parse(query);
        bool inTitle = terms.Any(t => Contains(title,t.Text,true,true));
        var bodyTerms = terms.Where(t => !t.TitleOnly).ToList();
        List<Passage> hits = [];
        if (bodyTerms.Count == 0) return (inTitle,hits);
        for (int i = 0; i < messages.Count; i++)
        {
            int best = int.MaxValue, length = 0;
            foreach (var term in bodyTerms)
            {
                int start = FirstMatch(messages[i].Body,term.Text,true,true);
                if (start >= 0 && (start < best || start == best && term.Text.Length > length))
                { best = start; length = term.Text.Length; }
            }
            if (length > 0) hits.Add(new(i,best,length));
        }
        return (inTitle,hits);
    }

    internal static async Task<List<ArchiveEntry>> Find(IEnumerable<ArchiveEntry> entries, string query,
        Func<ArchiveEntry,TextReader?> openIndex, Func<ArchiveEntry,List<VisibleMessage>> messages, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(query)) return entries.ToList();
        var terms = Parse(query);
        if (terms.Count == 0) return [];
        var hits = new List<(ArchiveEntry Chat,int Score)>();
        var buffer = new char[16384];
        int overlap = terms.Max(t => t.Text.Length) + 4;
        foreach (var chat in entries)
        {
            token.ThrowIfCancellationRequested();
            var found = terms.Select(t => Contains(chat.Title,t.Text,true,true)).ToArray();
            int remaining = terms.Where((t,i) => !t.TitleOnly && !found[i]).Count();
            void Collect(string text,bool beginning,bool end)
            {
                for (int i=0; i<terms.Count; i++)
                {
                    if (found[i] || terms[i].TitleOnly) continue;
                    if (Contains(text,terms[i].Text,beginning,end)) { found[i]=true; remaining--; }
                }
            }

            if (remaining > 0)
            {
                using var reader = openIndex(chat);
                if (reader == null)
                {
                    foreach (var m in messages(chat))
                    {
                        token.ThrowIfCancellationRequested();
                        Collect(m.Body,true,true);
                        if (remaining == 0) break;
                    }
                }
                else
                {
                    string tail = "";
                    long processed = 0;
                    while (remaining > 0)
                    {
                        int n = await reader.ReadAsync(buffer.AsMemory(),token).ConfigureAwait(false);
                        bool beginning = processed == tail.Length;
                        if (n == 0) { Collect(tail,beginning,true); break; }
                        string part = tail + new string(buffer,0,n);
                        Collect(part,beginning,false);
                        processed += n;
                        tail = part[^Math.Min(part.Length,overlap)..];
                    }
                }
            }
            int score = found.Count(x => x);
            if (score > 0) hits.Add((chat,score));
        }
        return hits.OrderByDescending(hit => hit.Score).Select(hit => hit.Chat).ToList();
    }
}
