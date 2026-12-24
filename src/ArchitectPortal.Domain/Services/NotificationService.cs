using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ArchitectPortal.Domain.Services;

/// <summary>
/// Notifications are added to the same save as the change they describe. Browsers are told after that save.
/// </summary>
public class NotificationService(IPortalDb db, PortalClock clock, IRealtimeNotifier realtime, ICurrentUser user)
{
    private readonly HashSet<int> _staff = [];
    private int? _account;

    public void Customer(ArchRequest r, string title, string? body = null, string? link = null)
    {
        if (r.PortalAccountId is not { } accountId) return;
        db.Notifications.Add(new Notification
        {
            PortalAccountId = accountId, RequestId = r.Id, Link = link, Title = title, Body = Shorten(body), CreatedUtc = clock.UtcNow
        });
        _account = accountId;
    }

    public Task StaffAsync(ArchRequest r, string title, string? body, CancellationToken ct, params StaffRole[] roles) =>
        StaffAsync(r.Id, null, title, body, ct, roles);

    public async Task StaffAsync(int? requestId, string? link, string title, string? body, CancellationToken ct, params StaffRole[] roles)
    {
        var ids = await db.StaffUsers.Where(u => u.Active && roles.Contains(u.Role)).Select(u => u.Id).ToListAsync(ct);
        foreach (var id in ids) StaffMember(id, requestId, link, title, body);
    }

    /// <summary>Nobody is told about their own action, and nobody twice about the same one.</summary>
    public void StaffMember(int id, int? requestId, string? link, string title, string? body)
    {
        if (id == user.StaffId || !_staff.Add(id)) return;
        db.Notifications.Add(new Notification
        {
            StaffUserId = id, RequestId = requestId, Link = link, Title = title, Body = Shorten(body), CreatedUtc = clock.UtcNow
        });
    }

    public async Task SaveAndPublishAsync(ArchRequest r, CancellationToken ct = default)
    {
        await db.SaveChangesAsync(ct);
        await realtime.RequestChangedAsync(r.Id, r.PortalAccountId, ct);
        await TellAsync(ct);
    }

    /// <summary>For changes that belong to no request.</summary>
    public async Task SaveAndPublishAsync(CancellationToken ct = default)
    {
        await db.SaveChangesAsync(ct);
        await TellAsync(ct);
    }

    private async Task TellAsync(CancellationToken ct)
    {
        if (_staff.Count > 0 || _account != null) await realtime.NotifiedAsync(_staff.ToArray(), _account, ct);
        _staff.Clear();
        _account = null;
    }

    private static string? Shorten(string? s) => s is { Length: > 300 } ? s[..297] + "..." : s;
}
