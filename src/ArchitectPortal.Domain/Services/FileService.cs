using System.Text;
using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using Microsoft.Extensions.Options;

namespace ArchitectPortal.Domain.Services;

/// <summary>Checks an upload by its extension, size and first bytes, then stores it under a random name.</summary>
public class FileService
{
    /// <summary>What the browser calls this type, and the bytes a real file of this type starts with.</summary>
    private record FileType(string ContentType, byte[]? FirstBytes);

    private static readonly FileType Pdf = new("application/pdf", Encoding.ASCII.GetBytes("%PDF-"));
    private static readonly FileType Jpeg = new("image/jpeg", new byte[] { 0xFF, 0xD8, 0xFF });
    private static readonly FileType Png = new(
        "image/png",
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }
    );
    private static readonly FileType Dwg = new("application/acad", Encoding.ASCII.GetBytes("AC10"));

    // DXF is plain text with no fixed first bytes.
    private static readonly FileType Dxf = new("application/dxf", null);

    private static readonly Dictionary<string, FileType> Pictures = new()
    {
        [".jpg"] = Jpeg,
        [".jpeg"] = Jpeg,
        [".png"] = Png,
    };

    private static readonly Dictionary<string, FileType> Documents = new()
    {
        [".pdf"] = Pdf,
        [".jpg"] = Jpeg,
        [".jpeg"] = Jpeg,
        [".png"] = Png,
    };

    private static readonly Dictionary<string, FileType> Drawings = new()
    {
        [".pdf"] = Pdf,
        [".jpg"] = Jpeg,
        [".jpeg"] = Jpeg,
        [".png"] = Png,
        [".dwg"] = Dwg,
        [".dxf"] = Dxf,
    };

    private readonly IFileStore _store;
    private readonly PortalClock _clock;
    private readonly IOptions<PortalOptions> _options;

    public FileService(IFileStore store, PortalClock clock, IOptions<PortalOptions> options)
    {
        _store = store;
        _clock = clock;
        _options = options;
    }

    public async Task<StoredFile> StoreAsync(
        ArchRequest request,
        UploadedFile file,
        FileCategory category,
        SenderType by,
        string byName,
        CancellationToken ct = default
    )
    {
        var allowed = category switch
        {
            FileCategory.Drawing => Drawings,
            FileCategory.InspectionPhoto => Pictures,
            _ => Documents,
        };
        var max = category == FileCategory.Drawing ? _options.Value.MaxDrawingBytes : _options.Value.MaxDocumentBytes;
        var (name, type) = await CheckAsync(file, allowed, max, ct);
        return new StoredFile
        {
            RequestId = request.Id,
            Category = category,
            OriginalName = name,
            ContentType = type,
            SizeBytes = file.Length,
            StorageKey = await _store.SaveAsync(file.Content, ct),
            UploadedByType = by,
            UploadedBy = byName,
            UploadedUtc = _clock.UtcNow,
        };
    }

    /// <summary>Checks a customer's own papers without storing anything, so that a form with one bad file leaves nothing behind.</summary>
    public Task CheckCustomerFileAsync(UploadedFile file, CustomerFileKind kind, CancellationToken ct = default)
    {
        return CheckAsync(
            file,
            kind == CustomerFileKind.Photo ? Pictures : Documents,
            _options.Value.MaxDocumentBytes,
            ct
        );
    }

    public async Task<CustomerFile> StoreCustomerFileAsync(
        UploadedFile file,
        CustomerFileKind kind,
        CancellationToken ct = default
    )
    {
        var (name, type) = await CheckAsync(
            file,
            kind == CustomerFileKind.Photo ? Pictures : Documents,
            _options.Value.MaxDocumentBytes,
            ct
        );
        return new CustomerFile
        {
            Kind = kind,
            OriginalName = name,
            ContentType = type,
            SizeBytes = file.Length,
            StorageKey = await _store.SaveAsync(file.Content, ct),
            UploadedUtc = _clock.UtcNow,
        };
    }

    private static async Task<(string Name, string ContentType)> CheckAsync(
        UploadedFile file,
        Dictionary<string, FileType> allowed,
        long max,
        CancellationToken ct
    )
    {
        var name = CleanName(file.FileName);
        if (file.Length == 0)
        {
            throw new DomainRuleException($"\"{name}\" is empty.");
        }

        if (file.Length > max)
        {
            throw new DomainRuleException($"\"{name}\" is larger than {max / 1024 / 1024} MB.");
        }

        var extension = Path.GetExtension(name).ToLowerInvariant();
        if (!allowed.TryGetValue(extension, out var type))
        {
            var accepted = allowed.Keys.Select(k => k.TrimStart('.').ToUpperInvariant());
            throw new DomainRuleException($"This file type is not accepted. Use {string.Join(", ", accepted)}.");
        }

        if (type.FirstBytes != null)
        {
            var start = new byte[type.FirstBytes.Length];
            await file.Content.ReadAtLeastAsync(start, start.Length, throwOnEndOfStream: false, ct);
            file.Content.Position = 0;
            if (!start.SequenceEqual(type.FirstBytes))
            {
                throw new DomainRuleException(
                    $"The contents of \"{name}\" do not match its file type. Save it again and retry."
                );
            }
        }

        return (name, type.ContentType);
    }

    private static string CleanName(string raw)
    {
        // Some browsers send the whole path. Only the last part is the name.
        var name = raw.Replace('\\', '/').Split('/').Last();
        var allowedLetters = name.Where(c => !char.IsControl(c) && !"<>:\"|?*".Contains(c));
        name = new string(allowedLetters.ToArray()).Trim();
        if (name.Length <= 200)
        {
            return name;
        }

        // Shorten the name but keep its extension.
        var extension = Path.GetExtension(name);
        if (extension.Length > 10)
        {
            return name.Substring(0, 200);
        }

        return name.Substring(0, 200 - extension.Length) + extension;
    }
}
