using System.Globalization;
using System.Text;

namespace UniverseLab.ChatArchiv.Win11;

internal static class CitationReport
{
    internal static Task SaveAsync(string path, IReadOnlyList<SourceContribution.FileResult> results,
        DateTimeOffset checkedAt, string archive)
    {
        if (results.Any(row => string.Equals(Path.GetFullPath(row.Path), Path.GetFullPath(path),
            StringComparison.OrdinalIgnoreCase)))
            throw new IOException("Bitte wähle für den Bericht eine andere Datei als die geprüften Belege.");

        var csv = new StringBuilder("\uFEFF");
        void Row(params string?[] fields)
        {
            csv.AppendJoin(';', fields.Select(Cell)).Append("\r\n");
        }
        Row("Prüfzeitpunkt", "Archivtyp", "Datei", "Dateipfad", "Ergebnis", "Prüfgrund",
            "Chat-ID laut Beleg", "Bestätigte Beitragsnummer", "Rolle laut Beleg", "SHA-256 laut Beleg");
        string stamp = checkedAt.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture);
        foreach (var row in results)
        {
            Row(stamp, archive, Path.GetFileName(row.Path), row.Path, row.Index >= 0 ? "Bestätigt" : "Unbestätigt",
                row.Status, row.ChatId, row.Index >= 0 ? (row.Index + 1).ToString(CultureInfo.InvariantCulture) : "",
                row.Role switch { "user" => "Nutzer", "assistant" => "Assistent", _ => "" }, row.Digest);
        }
        return SourceContribution.SaveAsync(path, csv.ToString(), default);
    }

    private static string Cell(string? value)
    {
        value ??= "";
        var trimmed = value.AsSpan().TrimStart();
        if ((trimmed.Length > 0 && "=+-@".Contains(trimmed[0])) ||
            (value.Length > 0 && value[0] is '\t' or '\r' or '\n'))
            value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
