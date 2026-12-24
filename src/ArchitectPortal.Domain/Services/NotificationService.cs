using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ArchitectPortal.Domain.Services;

/// <summary>
/// Notifications are added to the same save as the change they describe. Browsers are told after that save.
/// </summary>
public class NotificationService
{
    private readonly HashSet<int> _staff = [];
    private int? _account;

    private readonly IPortalDb _db;
    private readonly PortalClock _clock;
    private readonly IRealtimeNotifier _realtime;
    private readonly ICurrentUser _user;

    public NotificationService(IPortalDb db, PortalClock clock, IRealtimeNotifier realtime, ICurrentUser user)
    {
        _db = db;
        _clock = clock;
        _realtime = realtime;
        _user = user;
    }

    public void Customer(ArchRequest request, string title, string? body = null, string? link = null)
    {
        if (request.PortalAccountId == null)
        {
            return;
        }

        _db.Notifications.Add(
            new Notification
            {
                PortalAccountId = request.PortalAccountId,
                RequestId = request.Id,
                Link = link,
                Title = title,
                Body = Shorten(body),
                CreatedUtc = _clock.UtcNow,
            }
        );
        _account = request.PortalAccountId;
    }

    public Task StaffAsync(
        ArchRequest request,
        string title,
        string? body,
        CancellationToken ct,
        params StaffRole[] roles
    )
    {
        return StaffAsync(request.Id, null, title, body, ct, roles);
    }

    public async Task StaffAsync(
        int? requestId,
        string? link,
        string title,
        string? body,
        CancellationToken ct,
        params StaffRole[] roles
    )
    {
        var ids = await _db.StaffUsers.Where(u => u.Active && roles.Contains(u.Role)).Select(u => u.Id).ToListAsync(ct);
        foreach (var id in ids)
        {
            StaffMember(id, requestId, link, title, body);
        }
    }

    /// <summary>Nobody is told about their own action, and nobody twice about the same one.</summary>
    public void StaffMember(int id, int? requestId, string? link, string title, string? body)
    {
        if (id == _user.StaffId || !_staff.Add(id))
        {
            return;
        }

        _db.Notifications.Add(
            new Notification
            {
                StaffUserId = id,
                RequestId = requestId,
                Link = link,
                Title = title,
                Body = Shorten(body),
                CreatedUtc = _clock.UtcNow,
            }
        );
    }

    public async Task SaveAndPublishAsync(ArchRequest request, CancellationToken ct = default)
    {
        await _db.SaveChangesAsync(ct);
        await _realtime.RequestChangedAsync(request.Id, request.PortalAccountId, ct);
        await TellAsync(ct);
    }

    /// <summary>For changes that belong to no request.</summary>
    public async Task SaveAndPublishAsync(CancellationToken ct = default)
    {
        await _db.SaveChangesAsync(ct);
        await TellAsync(ct);
    }

    private async Task TellAsync(CancellationToken ct)
    {
        if (_staff.Count > 0 || _account != null)
        {
            await _realtime.NotifiedAsync(_staff.ToArray(), _account, ct);
        }

        _staff.Clear();
        _account = null;
    }

    private static string? Shorten(string? value)
    {
        if (value == null || value.Length <= 300)
        {
            return value;
        }

        return value.Substring(0, 297) + "...";
    }
}
