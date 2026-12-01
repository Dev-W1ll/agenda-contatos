using System.Text;
using Agenda.Api.Data;
using Agenda.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Agenda.Api.Services;

/// <summary>
/// Importação CSV "tolerante": arquivo inválido (vazio, sem cabeçalho esperado) falha inteiro com 400;
/// já uma linha ruim é apenas rejeitada, com motivo, e o restante do lote é importado.
/// Colunas esperadas (qualquer ordem, delimitador , ou ;): nome, email, telefone.
/// </summary>
public class CsvImportService(AgendaDbContext db, ContactService contacts, TimeProvider time)
{
    public const int MaxRows = 10_000;

    public async Task<ImportReport> ImportAsync(Stream stream, CancellationToken ct = default)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var text = await reader.ReadToEndAsync(ct);
        if (string.IsNullOrWhiteSpace(text)) throw Invalid("CSV_EMPTY", "O arquivo está vazio.");

        // Linhas totalmente em branco são ignoradas (não contam como rejeitadas).
        var records = CsvParser.Parse(text, DetectDelimiter(text))
            .Where(r => r.Malformed || r.Fields.Any(f => !string.IsNullOrWhiteSpace(f)))
            .ToList();
        if (records.Count == 0) throw Invalid("CSV_EMPTY", "O arquivo está vazio.");

        var header = records[0].Fields.Select(h => h.Trim().ToLowerInvariant()).ToList();
        int iNome = header.IndexOf("nome"),
            iEmail = header.FindIndex(h => h is "email" or "e-mail"),
            iTel = header.IndexOf("telefone");
        if (iNome < 0 || iEmail < 0 || iTel < 0)
            throw Invalid("CSV_INVALID_HEADER", "Cabeçalho inválido: a primeira linha deve conter as colunas nome, email e telefone.");

        var rows = records.Skip(1).ToList();
        if (rows.Count == 0) throw Invalid("CSV_EMPTY", "O arquivo não tem linhas de dados.");
        if (rows.Count > MaxRows) throw Invalid("CSV_TOO_LARGE", $"O arquivo excede o limite de {MaxRows} linhas.");

        await contacts.PurgeExpiredAsync(ct);

        // Um único SELECT com os telefones existentes (ativos + lixeira) evita uma query por linha.
        // Para milhões de contatos seria preciso outra estratégia (ver README: "o que deixei de fora").
        var existing = await db.Contacts
            .Where(c => c.Telefone != null)
            .Select(c => new { Telefone = c.Telefone!, Trashed = c.DeletedAt != null })
            .ToDictionaryAsync(x => x.Telefone, x => x.Trashed, ct);

        var seenInFile = new Dictionary<string, int>(); // telefone -> linha onde foi aceito
        var rejections = new List<RejectedRow>();
        var imported = 0;
        var now = time.GetUtcNow().UtcDateTime;

        foreach (var row in rows)
        {
            var phone = iTel < row.Fields.Count && !string.IsNullOrWhiteSpace(row.Fields[iTel])
                ? row.Fields[iTel].Trim()
                : null;

            if (row.Malformed)
            {
                rejections.Add(new(row.Line, phone, "LINHA_MALFORMADA", "Aspas não fechadas."));
                continue;
            }
            if (row.Fields.Count > header.Count)
            {
                rejections.Add(new(row.Line, phone, "LINHA_MALFORMADA",
                    $"Colunas a mais: esperado {header.Count}, encontrado {row.Fields.Count}."));
                continue;
            }

            string Get(int i) => i < row.Fields.Count ? row.Fields[i] : ""; // colunas faltando viram vazio

            var errors = ContactRules.Validate(Get(iNome), Get(iEmail), Get(iTel), out var valid);
            if (errors.Count > 0)
            {
                rejections.Add(new(row.Line, phone, errors[0].Code, string.Join(" ", errors.Select(e => e.Message))));
                continue;
            }

            if (seenInFile.TryGetValue(valid.Telefone, out var firstLine))
            {
                rejections.Add(new(row.Line, phone, "TELEFONE_DUPLICADO_NO_ARQUIVO",
                    $"Telefone repetido no arquivo (já usado na linha {firstLine})."));
                continue;
            }

            if (existing.TryGetValue(valid.Telefone, out var trashed))
            {
                rejections.Add(new(row.Line, phone, "TELEFONE_DUPLICADO",
                    trashed ? "Telefone pertence a um contato na lixeira." : "Telefone já cadastrado."));
                continue;
            }

            db.Contacts.Add(new Contact
            {
                Id = Guid.NewGuid(),
                Nome = valid.Nome,
                Email = valid.Email,
                Telefone = valid.Telefone,
                CreatedAt = now
            });
            seenInFile[valid.Telefone] = row.Line;
            imported++;
        }

        try
        {
            await db.SaveChangesAsync(ct); // um commit só: as linhas válidas entram juntas
        }
        catch (DbUpdateException ex) when (ContactService.IsUniqueViolation(ex))
        {
            // Só acontece se outro cliente cadastrou um dos telefones DURANTE a importação.
            throw new DomainException(409, "PHONE_DUPLICATE",
                "Conflito de telefone com um cadastro simultâneo. Tente importar novamente.");
        }

        return new ImportReport(rows.Count, imported, rejections.Count, rejections);
    }

    private static DomainException Invalid(string code, string message) => new(400, code, message);

    private static char DetectDelimiter(string text)
    {
        var first = text.TrimStart().Split('\n', 2)[0];
        return first.Count(c => c == ';') > first.Count(c => c == ',') ? ';' : ',';
    }
}
