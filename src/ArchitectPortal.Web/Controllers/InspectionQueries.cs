using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ArchitectPortal.Web.Controllers;

public static class InspectionQueries
{
    public static IQueryable<Inspection> Full(IPortalDb db)
    {
        return db
            .Inspections.AsNoTracking()
            .AsSplitQuery()
            .Include(i => i.Request)
            .Include(i => i.Stage)
            .Include(i => i.Engineer)
            .Include(i => i.Drawing)
                .ThenInclude(d => d!.File)
            .Include(i => i.Checks.OrderBy(c => c.Id))
            .Include(i => i.Files.OrderBy(f => f.Id));
    }

    /// <summary>Visits whose stage was decided again on a later visit.</summary>
    public static IQueryable<Inspection> Followed(IPortalDb db)
    {
        return db
            .Inspections.AsNoTracking()
            .Where(i =>
                db.Inspections.Any(x =>
                    x.RequestId == i.RequestId
                    && x.StageId == i.StageId
                    && x.VisitNo > i.VisitNo
                    && (
                        x.Status == InspectionStatus.Released
                        || x.Status == InspectionStatus.Hold
                        || x.Status == InspectionStatus.Reinspection
                    )
                )
            );
    }

    /// <summary>The latest decision on the same stage after this visit, if there is one.</summary>
    public static Task<Inspection?> NextAsync(IPortalDb db, Inspection inspection, CancellationToken ct)
    {
        return db
            .Inspections.AsNoTracking()
            .Where(x =>
                x.RequestId == inspection.RequestId
                && x.StageId == inspection.StageId
                && x.VisitNo > inspection.VisitNo
                && (
                    x.Status == InspectionStatus.Released
                    || x.Status == InspectionStatus.Hold
                    || x.Status == InspectionStatus.Reinspection
                )
            )
            .OrderByDescending(x => x.VisitNo)
            .FirstOrDefaultAsync(ct);
    }
}
