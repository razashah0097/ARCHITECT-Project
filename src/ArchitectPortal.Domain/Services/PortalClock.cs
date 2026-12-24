using ArchitectPortal.Domain.Common;
using Microsoft.Extensions.Options;

namespace ArchitectPortal.Domain.Services;

/// <summary>Times are stored in UTC. Dates such as due dates follow the department's time zone.</summary>
public class PortalClock
{
    private readonly TimeProvider _time;
    private readonly TimeZoneInfo _zone;

    public PortalClock(TimeProvider time, IOptions<PortalOptions> options)
    {
        _time = time;
        _zone = TimeZoneInfo.FindSystemTimeZoneById(options.Value.TimeZone);
    }

    public DateTime UtcNow => _time.GetUtcNow().UtcDateTime;

    public DateOnly Today => DateOnly.FromDateTime(ToLocal(UtcNow));

    public DateTime ToLocal(DateTime utc)
    {
        return TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), _zone);
    }

    public DateTime StartOfDayUtc(DateOnly date)
    {
        return TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(TimeOnly.MinValue), _zone);
    }
}
