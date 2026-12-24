using ArchitectPortal.Domain.Abstractions;
using Microsoft.Extensions.Options;

namespace ArchitectPortal.Data.Storage;

public class FileStorageOptions
{
    /// <summary>A folder outside the web root. Back it up together with the database.</summary>
    public string RootPath { get; set; } = "App_Data/files";
}

public class DiskFileStore(IOptions<FileStorageOptions> options) : IFileStore
{
    private readonly string _root = Path.GetFullPath(options.Value.RootPath);

    public async Task<string> SaveAsync(Stream content, CancellationToken ct = default)
    {
        var name = Guid.NewGuid().ToString("N");
        var path = PathFor(name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        await content.CopyToAsync(file, ct);
        return name;
    }

    public Stream OpenRead(string storageKey) => new FileStream(PathFor(storageKey), FileMode.Open, FileAccess.Read, FileShare.Read);

    public void Delete(string storageKey) => File.Delete(PathFor(storageKey));

    private string PathFor(string key) => Guid.TryParseExact(key, "N", out _)
        ? Path.Combine(_root, key[..2], key)
        : throw new ArgumentException("Invalid storage key.", nameof(key));
}
