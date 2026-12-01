using Agenda.Api.Domain;

namespace Agenda.Api.Services;

public record ContactInput(string? Nome, string? Email, string? Telefone);

public record ContactDto(
    Guid Id,
    string? Nome,
    string? Email,
    string? Telefone,
    DateTime CreatedAt,
    DateTime? DeletedAt,
    DateTime? RestorableUntil,
    string Status)
{
    public static ContactDto From(Contact c) => new(
        c.Id, c.Nome, c.Email, c.Telefone,
        Utc(c.CreatedAt)!.Value, Utc(c.DeletedAt), Utc(c.RestorableUntil),
        c.Status.ToString().ToLowerInvariant());

    // SQLite devolve DateTime com Kind=Unspecified; marcamos como UTC para o JSON sair com "Z".
    private static DateTime? Utc(DateTime? d) => d is null ? null : DateTime.SpecifyKind(d.Value, DateTimeKind.Utc);
}

public record RejectedRow(int Line, string? Phone, string Code, string Reason);

public record ImportReport(int TotalRows, int Imported, int Rejected, List<RejectedRow> Rejections);

public record ErrorResponse(string Code, string Message);
