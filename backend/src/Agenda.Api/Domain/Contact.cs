namespace Agenda.Api.Domain;

public enum ContactStatus { Active, Trashed, Anonymized }

/// <summary>
/// Contato + as regras de ciclo de vida (excluir, restaurar, anonimizar).
/// As regras ficam aqui (e não no controller) para serem testáveis sem banco.
///
/// Ciclo de vida:
///   Active --SoftDelete--> Trashed --Restore (até 30 dias)--> Active
///   Active/Trashed --Anonymize (LGPD ou expiração dos 30 dias)--> Anonymized (irreversível)
/// </summary>
public class Contact
{
    /// <summary>Janela de restauração. Fonte única da regra dos "30 dias".</summary>
    public const int RestoreWindowDays = 30;

    public Guid Id { get; set; }

    // Anuláveis porque a anonimização apaga os três campos pessoais.
    public string? Nome { get; set; }
    public string? Email { get; set; }
    /// <summary>Somente dígitos, já normalizado (ex.: 11912345678). Índice único no banco.</summary>
    public string? Telefone { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime? DeletedAt { get; set; }
    public DateTime? AnonymizedAt { get; set; }

    /// <summary>Calculado (não persistido): se a janela mudar, não há dado antigo para migrar.</summary>
    public DateTime? RestorableUntil => DeletedAt?.AddDays(RestoreWindowDays);

    public ContactStatus Status =>
        AnonymizedAt != null ? ContactStatus.Anonymized :
        DeletedAt != null ? ContactStatus.Trashed :
        ContactStatus.Active;

    /// <summary>Contato anonimizado "não existe" para edição; contato na lixeira exige restore antes.</summary>
    public void EnsureEditable()
    {
        switch (Status)
        {
            case ContactStatus.Anonymized:
                throw DomainException.NotFound();
            case ContactStatus.Trashed:
                throw new DomainException(409, "CONTACT_TRASHED",
                    "O contato está na lixeira. Restaure-o antes de alterá-lo.");
        }
    }

    public void SoftDelete(DateTime nowUtc)
    {
        EnsureEditable();
        DeletedAt = nowUtc;
    }

    public void Restore(DateTime nowUtc)
    {
        if (Status == ContactStatus.Anonymized)
            throw new DomainException(410, "ANONYMIZED",
                "Contato anonimizado (LGPD): não pode ser restaurado.");

        if (Status == ContactStatus.Active)
            throw new DomainException(409, "NOT_DELETED", "O contato não está na lixeira.");

        // Limite inclusivo: no instante exato dos 30 dias ainda é possível restaurar.
        if (nowUtc > RestorableUntil)
            throw new DomainException(410, "RESTORE_WINDOW_EXPIRED",
                $"O prazo de {RestoreWindowDays} dias para restaurar este contato expirou.");

        DeletedAt = null;
    }

    /// <summary>
    /// Anonimização irreversível: apaga os dados pessoais e mantém apenas um "tombstone"
    /// (Id aleatório + datas). Idempotente.
    /// </summary>
    public void Anonymize(DateTime nowUtc)
    {
        if (Status == ContactStatus.Anonymized) return;

        DeletedAt ??= nowUtc;
        AnonymizedAt = nowUtc;
        Nome = null;
        Email = null;
        Telefone = null; // libera o telefone (índice único ignora NULL)
    }
}
