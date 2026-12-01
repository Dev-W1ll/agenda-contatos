using Agenda.Api.Domain;
using Agenda.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Agenda.Api.Controllers;

/// <summary>
/// Converte DomainException no formato de erro padrão: { "code": "...", "message": "..." } + status HTTP.
/// Um filtro (em vez de middleware) evita que erros esperados sejam logados como "exceção não tratada".
/// </summary>
public class DomainExceptionFilter : IExceptionFilter
{
    public void OnException(ExceptionContext context)
    {
        if (context.Exception is not DomainException ex) return;

        context.Result = new ObjectResult(new ErrorResponse(ex.Code, ex.Message)) { StatusCode = ex.Status };
        context.ExceptionHandled = true;
    }
}
