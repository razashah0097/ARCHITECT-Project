using ArchitectPortal.Domain.Services;

namespace ArchitectPortal.Web.Infrastructure;

/// <summary>Marks challans as expired once their due date has passed. Runs at start and then every hour.</summary>
public class ChallanExpiryWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<ChallanExpiryWorker> _log;

    public ChallanExpiryWorker(IServiceScopeFactory scopes, ILogger<ChallanExpiryWorker> log)
    {
        _scopes = scopes;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        do
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var count = await scope.ServiceProvider.GetRequiredService<ChallanService>().ExpireOverdueAsync(stop);
                if (count > 0)
                {
                    _log.LogInformation("{Count} challans expired", count);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogError(ex, "Challan expiry failed");
            }
        } while (await timer.WaitForNextTickAsync(stop));
    }
}
