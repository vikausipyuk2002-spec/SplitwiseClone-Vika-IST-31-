using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Moq;
using SplitwiseClone.Exceptions;
using SplitwiseClone.Services;
using Xunit;

namespace UnitTest1;

public class S3FileStorageServiceTests
{
    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private readonly Mock<IAmazonS3> _s3Mock = new();
    private readonly StorageOptions _validOptions = new()
    {
        BucketName = "splitwise-receipts",
        PresignedUrlExpiryMinutes = 15
    };

    [Fact]
    public async Task UploadAsync_SendsCorrectPutObjectRequest()
    {
        var service = new S3FileStorageService(_s3Mock.Object, Options.Create(_validOptions));
        using var ms = new MemoryStream([1, 2, 3]);

        await service.UploadAsync("receipts/1/a.jpg", ms, "image/jpeg");

        _s3Mock.Verify(s => s.PutObjectAsync(
            It.Is<PutObjectRequest>(r =>
                r.BucketName == "splitwise-receipts" &&
                r.Key == "receipts/1/a.jpg" &&
                r.ContentType == "image/jpeg" &&
                r.InputStream == ms),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GetPresignedUrlAsync_UsesConfiguredExpiryFromTimeProvider()
    {
        var fixedNow = new DateTimeOffset(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);
        var expectedExpires = fixedNow.UtcDateTime.AddMinutes(15);

        _s3Mock.Setup(s => s.GetPreSignedURLAsync(It.IsAny<GetPreSignedUrlRequest>()))
            .ReturnsAsync("https://neon.test/presigned");

        var service = new S3FileStorageService(
            _s3Mock.Object,
            Options.Create(_validOptions),
            new FixedTimeProvider(fixedNow));

        var result = await service.GetPresignedUrlAsync("receipts/1/a.jpg");

        Assert.Equal("https://neon.test/presigned", result.Url);
        Assert.Equal(expectedExpires, result.ExpiresAt);
        _s3Mock.Verify(s => s.GetPreSignedURLAsync(
            It.Is<GetPreSignedUrlRequest>(r =>
                r.BucketName == "splitwise-receipts" &&
                r.Key == "receipts/1/a.jpg" &&
                r.Verb == HttpVerb.GET &&
                r.Expires == expectedExpires)), Times.Once);
    }

    [Fact]
    public async Task DeleteAsync_SendsCorrectDeleteObjectRequest()
    {
        var service = new S3FileStorageService(_s3Mock.Object, Options.Create(_validOptions));

        await service.DeleteAsync("receipts/1/a.jpg");

        _s3Mock.Verify(s => s.DeleteObjectAsync(
            It.Is<DeleteObjectRequest>(r =>
                r.BucketName == "splitwise-receipts" &&
                r.Key == "receipts/1/a.jpg"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task UploadAsync_S3ThrowsException_ThrowsStorageUnavailableException()
    {
        _s3Mock.Setup(s => s.PutObjectAsync(It.IsAny<PutObjectRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AmazonS3Exception("S3 unavailable"));

        var service = new S3FileStorageService(_s3Mock.Object, Options.Create(_validOptions));
        using var ms = new MemoryStream([1, 2, 3]);

        await Assert.ThrowsAsync<StorageUnavailableException>(() =>
            service.UploadAsync("receipts/1/a.jpg", ms, "image/jpeg"));
    }

    [Fact]
    public async Task UploadAsync_EmptyConfiguration_ThrowsStorageUnavailableWithoutCallingS3()
    {
        var emptyOptions = Options.Create(new StorageOptions());
        var service = new S3FileStorageService(emptyOptions);
        using var ms = new MemoryStream([1, 2, 3]);

        await Assert.ThrowsAsync<StorageUnavailableException>(() =>
            service.UploadAsync("receipts/1/a.jpg", ms, "image/jpeg"));
    }
}