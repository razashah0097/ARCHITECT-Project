using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ArchitectPortal.Web.Controllers;

public static class RequestQueries
{
    public static IQueryable<ArchRequest> Full(IPortalDb db)
    {
        return db
            .Requests.AsNoTracking()
            .AsSplitQuery()
            .Include(r => r.CreatedByStaff)
            .Include(r => r.PortalAccount)
            .Include(r => r.Documents.OrderBy(d => d.Id))
                .ThenInclude(d => d.CurrentFile)
            .Include(r => r.Challans.OrderByDescending(c => c.Id))
            .Include(r => r.Messages.OrderBy(m => m.Id))
                .ThenInclude(m => m.Attachment)
            .Include(r => r.Messages)
                .ThenInclude(m => m.ReplyTo)
            .Include(r => r.History.OrderByDescending(h => h.Id))
            .Include(r => r.Drawings.OrderByDescending(d => d.Id))
                .ThenInclude(d => d.File);
    }
}
