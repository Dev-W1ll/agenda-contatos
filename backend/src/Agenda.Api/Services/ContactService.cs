using Agenda.Api.Data;
using Agenda.Api.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Agenda.Api.Services;

/// <summary>
/// Casos de uso de contato. Usa o DbContext direto (sem repositório): o EF Core já é a abstração
/// de persistência e, para este escopo, uma camada extra só adicionaria arquivos.
/// </summary>
public class ContactService(AgendaDbContext db, TimeProvider time, ILogger<ContactService> log)
{
    private DateTime Now => time.GetUtcNow().UtcDateTime;

    // ---------- Consultas ----------

    public async Task<List<ContactDto>> ListAsync(string? search, bool trash, CancellationToken ct = default)
    {
        var cutoff = Now.AddDays(-Contact.RestoreWindowDays);
        IQueryable<Contact> q = db.Contacts.AsNoTracking();

        // Lixeira = excluídos, ainda restauráveis e não anonimizados.
        q = trash
            ? q.Where(c => c.AnonymizedAt == null && c.DeletedAt != null && c.DeletedAt >= cutoff)
            : q.Where(c => c.DeletedAt == null);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            var like = $"%{term}%";
            var digits = PhoneNormalizer.Digits(term);
            var phoneLike = $"%{digits}%";

            // Busca por telefone usa só os dígitos digitados ("(11) 912" encontra "11912345678").
            q = digits.Length > 0
                ? q.Where(c => EF.Functions.Like(c.Nome!, like) || EF.Functions.Like(c.Email!, like) || EF.Functions.Like(c.Telefone!, phoneLike))
                : q.Where(c => EF.Functions.Like(c.Nome!, like) || EF.Functions.Like(c.Email!, like));
        }

        var items = await (trash ? q.OrderByDescending(c => c.DeletedAt) : q.OrderBy(c => c.Nome)).ToListAsync(ct);
        return items.Select(ContactDto.From).ToList();
    }

    public async Task<ContactDto> GetAsync(Guid id, CancellationToken ct = default)
    {
        var c = await FindAsync(id, ct);
        if (c.Status == ContactStatus.Anonymized) throw DomainException.NotFound();

        var now = Now;
        if (c.DeletedAt is { } deletedAt && deletedAt < now.AddDays(-Contact.RestoreWindowDays))
        {
            c.Anonymize(now);
            await db.SaveChangesAsync(ct);
            throw DomainException.NotFound();
        }

        return ContactDto.From(c);
    }

    // ---------- Comandos ----------

    public async Task<ContactDto> CreateAsync(ContactInput input, CancellationToken ct = default)
    {
        var valid = ValidateOrThrow(input);
        await PurgeExpiredAsync(ct); // libera telefones de contatos cujo prazo de 30 dias já passou
        await EnsurePhoneAvailableAsync(valid.Telefone, Guid.Empty, ct);

        var contact = new Contact
        {
            Id = Guid.NewGuid(),
            Nome = valid.Nome,
            Email = valid.Email,
            Telefone = valid.Telefone,
            CreatedAt = Now
        };
        db.Contacts.Add(contact);
        await SaveAsync(ct);
        return ContactDto.From(contact);
    }

    public async Task<ContactDto> UpdateAsync(Guid id, ContactInput input, CancellationToken ct = default)
    {
        var contact = await FindAsync(id, ct);
        contact.EnsureEditable();

        var valid = ValidateOrThrow(input);
        await PurgeExpiredAsync(ct);
        await EnsurePhoneAvailableAsync(valid.Telefone, contact.Id, ct); // exclui o próprio contato da checagem

        contact.Nome = valid.Nome;
        contact.Email = valid.Email;
        contact.Telefone = valid.Telefone;
        await SaveAsync(ct);
        return ContactDto.From(contact);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var contact = await FindAsync(id, ct);
        contact.SoftDelete(Now);
        await db.SaveChangesAsync(ct);
    }

    public async Task<ContactDto> RestoreAsync(Guid id, CancellationToken ct = default)
    {
        var contact = await FindAsync(id, ct);
        contact.Restore(Now);
        // Não há conflito de telefone possível: ele ficou reservado enquanto o contato estava na lixeira.
        await db.SaveChangesAsync(ct);
        return ContactDto.From(contact);
    }

    /// <summary>Exclusão definitiva (LGPD): anonimização irreversível. Funciona para ativo ou na lixeira.</summary>
    public async Task AnonymizeAsync(Guid id, CancellationToken ct = default)
    {
        var contact = await FindAsync(id, ct);
        if (contact.Status == ContactStatus.Anonymized) return; // idempotente

        contact.Anonymize(Now);
        await db.SaveChangesAsync(ct);

        // Log de auditoria SEM dado pessoal: o Id é um GUID aleatório e não identifica a pessoa.
        log.LogInformation("LGPD: contato {ContactId} anonimizado", contact.Id);
    }

    /// <summary>
    /// Anonimiza contatos cuja janela de 30 dias terminou (libera o telefone e remove o dado pessoal).
    /// Roda em background (a cada hora) e também "sob demanda" antes de checar duplicidade,
    /// então a regra nunca depende do job ter rodado.
    /// </summary>
    public async Task<int> PurgeExpiredAsync(CancellationToken ct = default)
    {
        var now = Now;
        var cutoff = now.AddDays(-Contact.RestoreWindowDays);

        var expired = await db.Contacts
            .Where(c => c.AnonymizedAt == null && c.DeletedAt != null && c.DeletedAt < cutoff)
            .ToListAsync(ct);

        foreach (var c in expired) c.Anonymize(now);
        if (expired.Count > 0) await db.SaveChangesAsync(ct);
        return expired.Count;
    }

    // ---------- Internos ----------

    private async Task<Contact> FindAsync(Guid id, CancellationToken ct) =>
        await db.Contacts.FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw DomainException.NotFound();

    private static ValidContact ValidateOrThrow(ContactInput input)
    {
        var errors = ContactRules.Validate(input.Nome, input.Email, input.Telefone, out var valid);
        if (errors.Count > 0)
            throw new DomainException(400, "VALIDATION", string.Join(" ", errors.Select(e => e.Message)));
        return valid;
    }

    /// <summary>Mensagem amigável de duplicidade (a garantia real é o índice único).</summary>
    private async Task EnsurePhoneAvailableAsync(string phone, Guid exceptId, CancellationToken ct)
    {
        var holder = await db.Contacts.AsNoTracking()
            .Where(c => c.Telefone == phone && c.Id != exceptId)
            .Select(c => new { c.DeletedAt })
            .FirstOrDefaultAsync(ct);

        if (holder is null) return;

        throw new DomainException(409, "PHONE_DUPLICATE",
            holder.DeletedAt is null
                ? "Já existe um contato com este telefone."
                : "Este telefone pertence a um contato na lixeira. Restaure-o ou aguarde o prazo de 30 dias.");
    }

    // Protege contra corrida: duas requisições simultâneas passam na checagem, mas só uma passa no índice único.
    private async Task SaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            throw new DomainException(409, "PHONE_DUPLICATE", "Já existe um contato com este telefone.");
        }
    }

    public static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is SqliteException { SqliteErrorCode: 19 }; // SQLITE_CONSTRAINT
}
