using Microsoft.AspNetCore.SignalR;

namespace ArchitectPortal.Web.Infrastructure;

[CustomerOnly]
public class CustomerHub : Hub
{
    public override async Task OnConnectedAsync()
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, $"customer-{Context.User!.Id()}");
        await base.OnConnectedAsync();
    }
}
