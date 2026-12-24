using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using Microsoft.Extensions.Options;

namespace ArchitectPortal.Domain.Services;

/// <summary>Checks an upload by its extension, size and first bytes, then stores it under a random name.</summary>
public class FileService(IFileStore store, PortalClock clock, IOptions<PortalOptions> options)
{
    private static readonly Dictionary<string, (string ContentType, byte[][] Signatures)> Documents = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = ("application/pdf", ["%PDF-"u8.ToArray()]),
        [".jpg"] = ("image/jpeg", [[0xFF, 0xD8, 0xFF]]),
        [".jpeg"] = ("image/jpeg", [[0xFF, 0xD8, 0xFF]]),
        [".png"] = ("image/png", [[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]])
    };

    private static readonly Dictionary<string, (string ContentType, byte[][] Signatures)> Drawings = new(Documents, StringComparer.OrdinalIgnoreCase)
    {
        [".dwg"] = ("application/acad", ["AC10"u8.ToArray()]),
        // DXF is plain text with no fixed first bytes.
        [".dxf"] = ("application/dxf", [])
    };

    private static readonly Dictionary<string, (string ContentType, byte[][] Signatures)> Pictures =
        Documents.Where(d => d.Key != ".pdf").ToDictionary(d => d.Key, d => d.Value, StringComparer.OrdinalIgnoreCase);

    public async Task<StoredFile> StoreAsync(ArchRequest r, UploadedFile file, FileCategory category, SenderType by, string byName, CancellationToken ct = default)
    {
        var allowed = category switch { FileCategory.Drawing => Drawings, FileCategory.InspectionPhoto => Pictures, _ => Documents };
        var max = category == FileCategory.Drawing ? options.Value.MaxDrawingBytes : options.Value.MaxDocumentBytes;
        var (name, type) = await CheckAsync(file, allowed, max, ct);
        return new StoredFile
        {
            RequestId = r.Id, Category = category, OriginalName = name, ContentType = type,
            SizeBytes = file.Length, StorageKey = await store.SaveAsync(file.Content, ct),
            UploadedByType = by, UploadedBy = byName, UploadedUtc = clock.UtcNow
        };
    }

    /// <summary>Checks a customer's own papers without storing anything, so that a form with one bad file leaves nothing behind.</summary>
    public Task CheckCustomerFileAsync(UploadedFile file, CustomerFileKind kind, CancellationToken ct = default) =>
        CheckAsync(file, kind == CustomerFileKind.Photo ? Pictures : Documents, options.Value.MaxDocumentBytes, ct);

    public async Task<CustomerFile> StoreCustomerFileAsync(UploadedFile file, CustomerFileKind kind, CancellationToken ct = default)
    {
        var (name, type) = await CheckAsync(file, kind == CustomerFileKind.Photo ? Pictures : Documents, options.Value.MaxDocumentBytes, ct);
        return new CustomerFile
        {
            Kind = kind, OriginalName = name, ContentType = type, SizeBytes = file.Length,
            StorageKey = await store.SaveAsync(file.Content, ct), UploadedUtc = clock.UtcNow
        };
    }

    private static async Task<(string Name, string ContentType)> CheckAsync(
        UploadedFile file, Dictionary<string, (string ContentType, byte[][] Signatures)> allowed, long max, CancellationToken ct)
    {
        var name = CleanName(file.FileName);
        if (file.Length == 0) throw new DomainRuleException($"\"{name}\" is empty.");
        if (file.Length > max) throw new DomainRuleException($"\"{name}\" is larger than {max / 1024 / 1024} MB.");
        if (!allowed.TryGetValue(Path.GetExtension(name), out var type))
            throw new DomainRuleException($"This file type is not accepted. Use {string.Join(", ", allowed.Keys.Select(k => k[1..].ToUpperInvariant()))}.");
        if (type.Signatures.Length > 0)
        {
            var head = new byte[8];
            var read = await file.Content.ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false, ct);
            file.Content.Position = 0;
            if (!type.Signatures.Any(s => read >= s.Length && head.AsSpan(0, s.Length).SequenceEqual(s)))
                throw new DomainRuleException($"The contents of \"{name}\" do not match its file type. Save it again and retry.");
        }
        return (name, type.ContentType);
    }

    private static string CleanName(string raw)
    {
        var name = raw.Replace('\\', '/').Split('/')[^1];
        name = new string(name.Where(c => !char.IsControl(c) && "<>:\"|?*".IndexOf(c) < 0).ToArray()).Trim();
        if (name.Length <= 200) return name;
        var ext = Path.GetExtension(name);
        return ext.Length > 10 ? name[..200] : name[..(200 - ext.Length)] + ext;
    }
}
