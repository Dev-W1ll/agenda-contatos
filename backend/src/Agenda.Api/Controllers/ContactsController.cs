using Agenda.Api.Domain;
using Agenda.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace Agenda.Api.Controllers;

[ApiController]
[Route("api/contacts")]
public class ContactsController(ContactService contacts, CsvImportService csv) : ControllerBase
{
    private const long MaxUploadBytes = 5_000_000;

    /// <summary>Lista contatos. status=active (padrão) ou status=trash (lixeira, ainda restauráveis).</summary>
    [HttpGet]
    public async Task<List<ContactDto>> List([FromQuery] string? search, [FromQuery] string? status, CancellationToken ct) =>
        await contacts.ListAsync(search, string.Equals(status, "trash", StringComparison.OrdinalIgnoreCase), ct);

    [HttpGet("{id:guid}")]
    public async Task<ContactDto> Get(Guid id, CancellationToken ct) => await contacts.GetAsync(id, ct);

    /// <summary>201 Created | 400 VALIDATION | 409 PHONE_DUPLICATE</summary>
    [HttpPost]
    public async Task<ActionResult<ContactDto>> Create(ContactInput input, CancellationToken ct)
    {
        var created = await contacts.CreateAsync(input, ct);
        return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
    }

    /// <summary>200 | 400 VALIDATION | 404 | 409 PHONE_DUPLICATE | 409 CONTACT_TRASHED</summary>
    [HttpPut("{id:guid}")]
    public async Task<ContactDto> Update(Guid id, ContactInput input, CancellationToken ct) =>
        await contacts.UpdateAsync(id, input, ct);

    /// <summary>Exclusão lógica (lixeira). Restaurável por 30 dias.</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await contacts.DeleteAsync(id, ct);
        return NoContent();
    }

    /// <summary>200 | 409 NOT_DELETED | 410 RESTORE_WINDOW_EXPIRED | 410 ANONYMIZED</summary>
    [HttpPost("{id:guid}/restore")]
    public async Task<ContactDto> Restore(Guid id, CancellationToken ct) => await contacts.RestoreAsync(id, ct);

    /// <summary>
    /// Exclusão definitiva (LGPD): anonimização IRREVERSÍVEL dos dados pessoais.
    /// Verbo POST de propósito: é uma ação explícita, não um DELETE que alguém dispara sem querer.
    /// </summary>
    [HttpPost("{id:guid}/anonymize")]
    public async Task<IActionResult> Anonymize(Guid id, CancellationToken ct)
    {
        await contacts.AnonymizeAsync(id, ct);
        return NoContent();
    }

    /// <summary>Importa CSV (multipart, campo "file"). Sempre 200 com relatório, exceto arquivo inválido (400).</summary>
    [HttpPost("import")]
    [RequestSizeLimit(MaxUploadBytes)]
    public async Task<ActionResult<ImportReport>> Import(IFormFile? file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
            throw new DomainException(400, "CSV_EMPTY", "Envie um arquivo .csv no campo 'file'.");
        if (!file.FileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
            throw new DomainException(400, "CSV_INVALID_FILE", "O arquivo deve ter a extensão .csv.");

        await using var stream = file.OpenReadStream();
        return await csv.ImportAsync(stream, ct);
    }
}
