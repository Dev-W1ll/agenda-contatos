namespace Agenda.Api.Domain;

/// <summary>
/// Erro de regra de negócio. Carrega o status HTTP e um código estável (Code):
/// o front e os testes dependem do Code, nunca do texto da mensagem.
/// </summary>
public class DomainException(int status, string code, string message) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;

    public static DomainException NotFound() => new(404, "NOT_FOUND", "Contato não encontrado.");
}
