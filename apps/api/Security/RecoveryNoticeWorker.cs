using Gccs.Domain.Identity;
using Gccs.Infrastructure.Identity;

namespace Gccs.Api.Security;

internal sealed class RecoveryNoticeWorker(IdentityLinkPlan plan, IServiceScopeFactory factory,
    ILogger<RecoveryNoticeWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = factory.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<RecoveryNoticeDelivery>().DeliverAsync(plan, stoppingToken);
            }
            catch (Exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError("Recovery notice processing failed. Check delivery before proceeding.");
            }
        }
    }
}
