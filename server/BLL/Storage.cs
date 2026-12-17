using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Options;

namespace BLL;

public interface IFileStorage
{
    Task SaveAsync(string key, Stream content, string contentType, string fileName);
    Task<Stream> OpenAsync(string key);
    Task DeleteAsync(string key);
    /// <summary>כתובת ציבורית לקובץ, או null כשאין כזו (בפיתוח).</summary>
    string? UrlOf(string key);
}

public class LocalStorage(IOptions<StorageOptions> o) : IFileStorage
{
    private string PathOf(string key) => Path.Combine(o.Value.Folder, Path.GetFileName(key));

    public async Task SaveAsync(string key, Stream content, string contentType, string fileName)
    {
        Directory.CreateDirectory(o.Value.Folder);
        await using var f = File.Create(PathOf(key));
        await content.CopyToAsync(f);
    }

    public Task<Stream> OpenAsync(string key) => File.Exists(PathOf(key))
        ? Task.FromResult<Stream>(File.OpenRead(PathOf(key))) : throw AppException.NotFound("הקובץ");

    public Task DeleteAsync(string key) { File.Delete(PathOf(key)); return Task.CompletedTask; }
    public string? UrlOf(string key) => null;
}

public class AzureStorage(IOptions<StorageOptions> o) : IFileStorage
{
    private readonly BlobContainerClient container = new(o.Value.ConnectionString, o.Value.Container);

    public async Task SaveAsync(string key, Stream content, string contentType, string fileName)
    {
        // גישת Blob: הקבצים אינם סודיים, וכל מי שיש לו קישור יכול לפתוח אותם. רשימת הקבצים אינה גלויה.
        // דורש Allow Blob anonymous access = Enabled ב־Storage account
        await container.CreateIfNotExistsAsync(PublicAccessType.Blob);
        await container.GetBlobClient(key).UploadAsync(content, new BlobUploadOptions
        {
            // בלי אלה הקובץ היה יורד בשם אקראי ובלי סוג
            HttpHeaders = new BlobHttpHeaders { ContentType = contentType, ContentDisposition = "inline; filename*=UTF-8''" + Uri.EscapeDataString(fileName) }
        });
    }

    public Task<Stream> OpenAsync(string key) => container.GetBlobClient(key).OpenReadAsync();
    public string? UrlOf(string key) => container.GetBlobClient(key).Uri.AbsoluteUri;
    public async Task DeleteAsync(string key) => await container.GetBlobClient(key).DeleteIfExistsAsync();
}
