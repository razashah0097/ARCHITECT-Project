using ArchitectPortal.Domain.Abstractions;
using Microsoft.Extensions.Options;

namespace ArchitectPortal.Data.Storage;

public class FileStorageOptions
{
    /// <summary>A folder outside the web root. Back it up together with the database.</summary>
    public string RootPath { get; set; } = "App_Data/files";
}

public class DiskFileStore : IFileStore
{
    private readonly string _root;

    public DiskFileStore(IOptions<FileStorageOptions> options)
    {
        _root = Path.GetFullPath(options.Value.RootPath);
    }

    public async Task<string> SaveAsync(Stream content, CancellationToken ct = default)
    {
        var name = Guid.NewGuid().ToString("N");
        var path = PathFor(name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        await content.CopyToAsync(file, ct);
        return name;
    }

    public Stream OpenRead(string storageKey)
    {
        return new FileStream(PathFor(storageKey), FileMode.Open, FileAccess.Read, FileShare.Read);
    }

    public void Delete(string storageKey) => File.Delete(PathFor(storageKey));

    private string PathFor(string key)
    {
        // The key must be one of our own random names, so that it can never point outside the folder.
        if (!Guid.TryParseExact(key, "N", out _))
        {
            throw new ArgumentException("Invalid storage key.", nameof(key));
        }

        var firstTwoLetters = key.Substring(0, 2);
        return Path.Combine(_root, firstTwoLetters, key);
    }
}
