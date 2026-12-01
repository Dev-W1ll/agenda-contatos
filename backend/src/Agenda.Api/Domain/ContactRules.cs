using System.Net.Mail;

namespace Agenda.Api.Domain;

public record FieldError(string Code, string Message);

/// <summary>Dados já validados e normalizados (trim, e-mail minúsculo, telefone só dígitos).</summary>
public readonly record struct ValidContact(string Nome, string Email, string Telefone);

/// <summary>
/// Validação única, usada pelo CRUD e pela importação CSV: as duas entradas
/// aplicam exatamente as mesmas regras e os mesmos códigos de erro.
/// </summary>
public static class ContactRules
{
    public const int MaxNameLength = 120;

    public static List<FieldError> Validate(string? nome, string? email, string? telefone, out ValidContact contact)
    {
        var errors = new List<FieldError>();

        var n = nome?.Trim() ?? "";
        if (n.Length == 0) errors.Add(new("NOME_AUSENTE", "Nome é obrigatório."));
        else if (n.Length > MaxNameLength) errors.Add(new("NOME_LONGO", $"Nome excede {MaxNameLength} caracteres."));

        var e = email?.Trim().ToLowerInvariant() ?? "";
        if (e.Length == 0) errors.Add(new("EMAIL_AUSENTE", "E-mail é obrigatório."));
        else if (!IsValidEmail(e)) errors.Add(new("EMAIL_INVALIDO", "E-mail inválido."));

        var digits = "";
        if (string.IsNullOrWhiteSpace(telefone))
            errors.Add(new("TELEFONE_AUSENTE", "Telefone é obrigatório."));
        else if (!PhoneNormalizer.TryNormalize(telefone, out digits))
            errors.Add(new("TELEFONE_INVALIDO", "Telefone inválido: informe DDD + número (10 ou 11 dígitos)."));

        contact = new ValidContact(n, e, digits);
        return errors;
    }

    private static bool IsValidEmail(string e)
    {
        if (e.Length > 254 || e.Contains(' ')) return false;
        // Address == e rejeita formas como "Ana <ana@x.com>"; o ponto no host rejeita "ana@localhost".
        return MailAddress.TryCreate(e, out var addr) && addr.Address == e && addr.Host.Contains('.');
    }
}
