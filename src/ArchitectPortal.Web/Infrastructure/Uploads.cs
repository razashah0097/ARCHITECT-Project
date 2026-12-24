using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using Microsoft.AspNetCore.Mvc;

namespace ArchitectPortal.Web.Infrastructure;

public static class Uploads
{
    public static UploadedFile Required(IFormFile? formFile)
    {
        var file = Optional(formFile);
        if (file == null)
        {
            throw new DomainRuleException("Choose a file first.");
        }

        return file;
    }

    public static UploadedFile? Optional(IFormFile? formFile)
    {
        return formFile == null
            ? null
            : new UploadedFile(formFile.FileName, formFile.OpenReadStream(), formFile.Length);
    }

    public static IReadOnlyList<UploadedFile> Many(List<IFormFile>? files)
    {
        if (files == null)
        {
            return [];
        }

        return files.Select(f => new UploadedFile(f.FileName, f.OpenReadStream(), f.Length)).ToList();
    }

    public static bool CanView(StoredFile file) => CanView(file.ContentType);

    private static bool CanView(string contentType) => contentType is "application/pdf" or "image/jpeg" or "image/png";

    /// <summary>
    /// Sent as a download unless the reader asked to view it. Only PDF and pictures open in the browser: their type was
    /// checked at upload and is stated here, so an uploaded file never runs as a page on this site.
    /// </summary>
    public static async Task<IActionResult> SendFileAsync(
        this Controller controller,
        StoredFile file,
        bool view,
        IPortalDb db,
        IFileStore store,
        ICurrentUser user,
        TimeProvider time
    )
    {
        await LogAsync(nameof(StoredFile), file.Id, view, db, user, time);
        return Send(controller, store, file.StorageKey, file.ContentType, file.OriginalName, view);
    }

    public static async Task<IActionResult> SendFileAsync(
        this Controller controller,
        CustomerFile file,
        bool view,
        IPortalDb db,
        IFileStore store,
        ICurrentUser user,
        TimeProvider time
    )
    {
        await LogAsync(nameof(CustomerFile), file.Id, view, db, user, time);
        return Send(controller, store, file.StorageKey, file.ContentType, file.OriginalName, view);
    }

    private static async Task LogAsync(
        string entity,
        int id,
        bool view,
        IPortalDb db,
        ICurrentUser user,
        TimeProvider time
    )
    {
        var log = new AuditLog
        {
            AtUtc = time.GetUtcNow().UtcDateTime,
            Actor = user.Name,
            IpAddress = user.IpAddress,
            Action = view ? "Viewed" : "Downloaded",
            Entity = entity,
            EntityId = id.ToString(),
        };
        db.AuditLogs.Add(log);
        await db.SaveChangesAsync();
    }

    private static FileStreamResult Send(
        Controller controller,
        IFileStore store,
        string storageKey,
        string contentType,
        string originalName,
        bool view
    )
    {
        var content = store.OpenRead(storageKey);
        if (view && CanView(contentType))
        {
            return controller.File(content, contentType);
        }

        return controller.File(content, contentType, originalName);
    }
}
