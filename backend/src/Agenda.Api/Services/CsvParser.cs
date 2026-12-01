using System.Text;

namespace Agenda.Api.Services;

/// <summary>Uma linha lógica do CSV. Line é a linha física (1-based) onde o registro começa.</summary>
public record CsvRecord(int Line, List<string> Fields, bool Malformed);

/// <summary>
/// Parser CSV mínimo (RFC 4180 simplificado): aspas, "" escapando aspas, delimitador e quebras de
/// linha dentro de campos entre aspas. ~40 linhas evitam uma dependência e deixam a regra visível.
/// </summary>
public static class CsvParser
{
    public static List<CsvRecord> Parse(string text, char delimiter)
    {
        var records = new List<CsvRecord>();
        var fields = new List<string>();
        var sb = new StringBuilder();
        var inQuotes = false;
        int line = 1, recordLine = 1;

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];

            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { sb.Append('"'); i++; }
                    else inQuotes = false;
                }
                else
                {
                    if (c == '\n') line++;
                    sb.Append(c);
                }
            }
            else if (c == '"' && sb.Length == 0) inQuotes = true; // aspas só abrem no início do campo
            else if (c == delimiter) { fields.Add(sb.ToString()); sb.Clear(); }
            else if (c == '\r') { /* CRLF: o \n seguinte fecha o registro */ }
            else if (c == '\n')
            {
                fields.Add(sb.ToString());
                sb.Clear();
                records.Add(new CsvRecord(recordLine, fields, false));
                fields = new List<string>();
                line++;
                recordLine = line;
            }
            else sb.Append(c);
        }

        if (inQuotes) // aspas nunca fechadas: registro malformado (engole até o fim do arquivo)
        {
            fields.Add(sb.ToString());
            records.Add(new CsvRecord(recordLine, fields, true));
        }
        else if (sb.Length > 0 || fields.Count > 0)
        {
            fields.Add(sb.ToString());
            records.Add(new CsvRecord(recordLine, fields, false));
        }

        return records;
    }
}
