using ArchitectPortal.Domain.Abstractions;
using Microsoft.AspNetCore.SignalR;

namespace ArchitectPortal.Web.Infrastructure;

/// <summary>Sends ids only. The browser then reloads the page through the normal access checks.</summary>
public class SignalRNotifier : IRealtimeNotifier
{
    private readonly IHubContext<StaffHub> _staff;
    private readonly IHubContext<CustomerHub> _customers;
    private readonly ILogger<SignalRNotifier> _log;

    public SignalRNotifier(
        IHubContext<StaffHub> staff,
        IHubContext<CustomerHub> customers,
        ILogger<SignalRNotifier> log
    )
    {
        _staff = staff;
        _customers = customers;
        _log = log;
    }

    public Task RequestChangedAsync(int requestId, int? portalAccountId, CancellationToken ct = default)
    {
        return Quietly(async () =>
        {
            await _staff.Clients.All.SendAsync("requestChanged", requestId, CancellationToken.None);
            if (portalAccountId != null)
            {
                await _customers
                    .Clients.Group($"customer-{portalAccountId}")
                    .SendAsync("requestChanged", requestId, CancellationToken.None);
            }
        });
    }

    public Task NotifiedAsync(IReadOnlyCollection<int> staffIds, int? portalAccountId, CancellationToken ct = default)
    {
        return Quietly(async () =>
        {
            if (staffIds.Count > 0)
            {
                await _staff
                    .Clients.Groups(staffIds.Select(i => $"staff-{i}").ToList())
                    .SendAsync("notified", CancellationToken.None);
            }

            if (portalAccountId != null)
            {
                await _customers
                    .Clients.Group($"customer-{portalAccountId}")
                    .SendAsync("notified", CancellationToken.None);
            }
        });
    }

    /// <summary>The change is already saved, so a failed push must not turn it into an error page.</summary>
    private async Task Quietly(Func<Task> send)
    {
        try
        {
            await send();
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Live update was not sent");
        }
    }
}
