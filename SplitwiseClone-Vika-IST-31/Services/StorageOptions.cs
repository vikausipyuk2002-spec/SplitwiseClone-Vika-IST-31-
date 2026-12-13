namespace SplitwiseClone.Services;

public class StorageOptions
{
    public string ServiceUrl { get; set; } = string.Empty;
    public string Region { get; set; } = string.Empty;
    public string BucketName { get; set; } = string.Empty;
    public string AccessKeyId { get; set; } = string.Empty;
    public string SecretAccessKey { get; set; } = string.Empty;
    public int PresignedUrlExpiryMinutes { get; set; } = 15;
    public long MaxFileSizeBytes { get; set; } = 5 * 1024 * 1024; // 5 МБ
}