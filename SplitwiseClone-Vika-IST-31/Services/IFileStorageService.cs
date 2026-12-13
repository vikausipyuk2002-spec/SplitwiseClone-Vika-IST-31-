namespace SplitwiseClone.Services;

public record PresignedUrlResult(string Url, DateTime ExpiresAt);

public interface IFileStorageService
{
    Task UploadAsync(string key, Stream content, string contentType, CancellationToken ct = default);
    Task<PresignedUrlResult> GetPresignedUrlAsync(string key, CancellationToken ct = default);
    Task DeleteAsync(string key, CancellationToken ct = default);
}