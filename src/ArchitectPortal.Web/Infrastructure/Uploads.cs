using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using Microsoft.AspNetCore.Mvc;

namespace ArchitectPortal.Web.Infrastructure;

public static class Uploads
{
    public static UploadedFile Required(IFormFile? f) => Optional(f) ?? throw new DomainRuleException("Choose a file first.");
    public static UploadedFile? Optional(IFormFile? f) => f == null ? null : new UploadedFile(f.FileName, f.OpenReadStream(), f.Length);

    public static IReadOnlyList<UploadedFile> Many(List<IFormFile>? files) => files?.Select(f => Optional(f)!).ToList() ?? [];

    public static bool CanView(StoredFile f) => CanView(f.ContentType);
    private static bool CanView(string contentType) => contentType is "application/pdf" or "image/jpeg" or "image/png";

    /// <summary>
    /// Sent as a download unless the reader asked to view it. Only PDF and pictures open in the browser: their type was
    /// checked at upload and is stated here, so an uploaded file never runs as a page on this site.
    /// </summary>
    public static Task<IActionResult> SendFileAsync(this Controller c, StoredFile file, bool view, IPortalDb db, IFileStore store, ICurrentUser user, TimeProvider time) =>
        SendAsync(c, (nameof(StoredFile), file.Id, file.StorageKey, file.ContentType, file.OriginalName), view, db, store, user, time);

    public static Task<IActionResult> SendFileAsync(this Controller c, CustomerFile file, bool view, IPortalDb db, IFileStore store, ICurrentUser user, TimeProvider time) =>
        SendAsync(c, (nameof(CustomerFile), file.Id, file.StorageKey, file.ContentType, file.OriginalName), view, db, store, user, time);

    private static async Task<IActionResult> SendAsync(Controller c, (string Entity, int Id, string StorageKey, string ContentType, string OriginalName) file, bool view,
        IPortalDb db, IFileStore store, ICurrentUser user, TimeProvider time)
    {
        db.AuditLogs.Add(new AuditLog
        {
            AtUtc = time.GetUtcNow().UtcDateTime, Actor = user.Name, IpAddress = user.IpAddress,
            Action = view ? "Viewed" : "Downloaded", Entity = file.Entity, EntityId = file.Id.ToString()
        });
        await db.SaveChangesAsync();
        if (view && CanView(file.ContentType)) return c.File(store.OpenRead(file.StorageKey), file.ContentType);
        return c.File(store.OpenRead(file.StorageKey), file.ContentType, file.OriginalName);
    }
}
