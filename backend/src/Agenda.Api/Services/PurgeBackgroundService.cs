namespace Agenda.Api.Services;

/// <summary>
/// Manutenção horária: anonimiza contatos cuja janela de restauração (30 dias) expirou.
/// É uma otimização/higiene: a regra de negócio não depende dela (o serviço também purga sob demanda).
/// Em produção com várias instâncias, isso viraria um job agendado único (Hangfire, cron, etc.).
/// </summary>
public class PurgeBackgroundService(IServiceScopeFactory scopes, ILogger<PurgeBackgroundService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    var service = scope.ServiceProvider.GetRequiredService<ContactService>();
                    var count = await service.PurgeExpiredAsync(stoppingToken);
                    if (count > 0) log.LogInformation("Purga: {Count} contato(s) expirado(s) anonimizado(s)", count);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    log.LogError(ex, "Falha na purga de contatos expirados");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // encerramento normal da aplicação
        }
    }
}
