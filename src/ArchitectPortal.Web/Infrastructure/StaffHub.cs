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
