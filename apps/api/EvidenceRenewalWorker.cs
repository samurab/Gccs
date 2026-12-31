using Gccs.Application.Notifications;

namespace Gccs.Api;

public sealed class EvidenceRenewalWorker(IServiceScopeFactory scopes, ILogger<EvidenceRenewalWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try
            {
                await using var scan = scopes.CreateAsyncScope();
                var processor = scan.ServiceProvider.GetRequiredService<IEvidenceRenewalProcessor>();
                foreach (var id in await processor.TenantsAsync(stoppingToken))
                {
                    stoppingToken.ThrowIfCancellationRequested();
                    try
                    {
                        await using var scope = scopes.CreateAsyncScope();
                        await scope.ServiceProvider.GetRequiredService<IEvidenceRenewalProcessor>()
                            .ProcessAsync(id, stoppingToken);
                    }
                    catch (Exception e) when (!stoppingToken.IsCancellationRequested)
                    {
                        logger.LogWarning("Tenant renewal notification processing failed ({Type}).", e.GetType().Name);
                    }
                }
            }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Renewal notification scan failed ({Type}).", e.GetType().Name);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
