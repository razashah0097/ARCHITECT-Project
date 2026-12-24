using ArchitectPortal.Domain.Abstractions;
using Microsoft.AspNetCore.SignalR;

namespace ArchitectPortal.Web.Infrastructure;

[StaffOnly]
public class StaffHub : Hub
{
    public override async Task OnConnectedAsync()
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, $"staff-{Context.User!.Id()}");
        await base.OnConnectedAsync();
    }
}

[CustomerOnly]
public class CustomerHub : Hub
{
    public override async Task OnConnectedAsync()
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, $"customer-{Context.User!.Id()}");
        await base.OnConnectedAsync();
    }
}

/// <summary>Sends ids only. The browser then reloads the page through the normal access checks.</summary>
public class SignalRNotifier(IHubContext<StaffHub> staff, IHubContext<CustomerHub> customers, ILogger<SignalRNotifier> log) : IRealtimeNotifier
{
    public Task RequestChangedAsync(int requestId, int? portalAccountId, CancellationToken ct = default) => Quietly(async () =>
    {
        await staff.Clients.All.SendAsync("requestChanged", requestId, CancellationToken.None);
        if (portalAccountId != null)
            await customers.Clients.Group($"customer-{portalAccountId}").SendAsync("requestChanged", requestId, CancellationToken.None);
    });

    public Task NotifiedAsync(IReadOnlyCollection<int> staffIds, int? portalAccountId, CancellationToken ct = default) => Quietly(async () =>
    {
        if (staffIds.Count > 0) await staff.Clients.Groups(staffIds.Select(i => $"staff-{i}").ToList()).SendAsync("notified", CancellationToken.None);
        if (portalAccountId != null) await customers.Clients.Group($"customer-{portalAccountId}").SendAsync("notified", CancellationToken.None);
    });

    /// <summary>The change is already saved, so a failed push must not turn it into an error page.</summary>
    private async Task Quietly(Func<Task> send)
    {
        try { await send(); }
        catch (Exception e) { log.LogWarning(e, "Live update was not sent"); }
    }
}
