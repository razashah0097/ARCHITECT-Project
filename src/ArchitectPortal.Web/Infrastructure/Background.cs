using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Services;

namespace ArchitectPortal.Web.Infrastructure;

/// <summary>Marks challans as expired once their due date has passed. Runs at start and then every hour.</summary>
public class ChallanExpiryWorker(IServiceScopeFactory scopes, ILogger<ChallanExpiryWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var n = await scope.ServiceProvider.GetRequiredService<ChallanService>().ExpireOverdueAsync(stop);
                if (n > 0) log.LogInformation("{Count} challans expired", n);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogError(e, "Challan expiry failed");
            }
        } while (await timer.WaitForNextTickAsync(stop));
    }
}

/// <summary>
/// Stands in until an SMS gateway is chosen. Replace the registration in Program.cs with a class that calls the
/// gateway. Until then customers sign in with a code issued at the counter.
/// </summary>
public class NoGatewaySmsSender(IHostEnvironment env, ILogger<NoGatewaySmsSender> log) : ISmsSender
{
    public Task SendAsync(string phone, string text, CancellationToken ct = default)
    {
        if (env.IsDevelopment()) log.LogInformation("SMS to {Phone}: {Text}", phone, text);
        else log.LogWarning("No SMS gateway is set up, so a sign-in code was not sent");
        return Task.CompletedTask;
    }
}
