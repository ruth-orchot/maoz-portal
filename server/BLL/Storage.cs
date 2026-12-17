using Azure.Storage.Blobs;
using Microsoft.Extensions.Options;

namespace BLL;

public interface IFileStorage
{
    Task SaveAsync(string key, Stream content);
    Task<Stream> OpenAsync(string key);
    Task DeleteAsync(string key);
}

public class LocalStorage(IOptions<StorageOptions> o) : IFileStorage
{
    private string PathOf(string key) => Path.Combine(o.Value.Folder, Path.GetFileName(key));

    public async Task SaveAsync(string key, Stream content)
    {
        Directory.CreateDirectory(o.Value.Folder);
        await using var f = File.Create(PathOf(key));
        await content.CopyToAsync(f);
    }

    public Task<Stream> OpenAsync(string key) => File.Exists(PathOf(key))
        ? Task.FromResult<Stream>(File.OpenRead(PathOf(key))) : throw AppException.NotFound("הקובץ");

    public Task DeleteAsync(string key) { File.Delete(PathOf(key)); return Task.CompletedTask; }
}

public class AzureStorage(IOptions<StorageOptions> o) : IFileStorage
{
    private readonly BlobContainerClient container = new(o.Value.ConnectionString, o.Value.Container);

    public async Task SaveAsync(string key, Stream content)
    {
        await container.CreateIfNotExistsAsync(); // בלי גישה ציבורית: הקבצים מוגשים רק דרך השרת
        await container.GetBlobClient(key).UploadAsync(content, overwrite: true);
    }

    public Task<Stream> OpenAsync(string key) => container.GetBlobClient(key).OpenReadAsync();
    public async Task DeleteAsync(string key) => await container.GetBlobClient(key).DeleteIfExistsAsync();
}
