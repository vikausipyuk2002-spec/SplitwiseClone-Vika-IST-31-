using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Options;
using SplitwiseClone.Exceptions;

namespace SplitwiseClone.Services;

public class S3FileStorageService : IFileStorageService, IDisposable
{
    private readonly StorageOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly Lazy<IAmazonS3> _clientLazy;
    private readonly bool _ownsClient;

    public S3FileStorageService(IOptions<StorageOptions> options, TimeProvider? timeProvider = null)
    {
        _options = options.Value;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _ownsClient = true;
        _clientLazy = new Lazy<IAmazonS3>(CreateS3Client);
    }

    // Конструктор для unit-тестів із моком IAmazonS3
    public S3FileStorageService(IAmazonS3 s3Client, IOptions<StorageOptions> options, TimeProvider? timeProvider = null)
    {
        _options = options.Value;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _ownsClient = false;
        _clientLazy = new Lazy<IAmazonS3>(() => s3Client);
    }

    public async Task UploadAsync(string key, Stream content, string contentType, CancellationToken ct = default)
    {
        EnsureConfigured();
        try
        {
            var request = new PutObjectRequest
            {
                BucketName = _options.BucketName,
                Key = key,
                InputStream = content,
                ContentType = contentType
            };

            await _clientLazy.Value.PutObjectAsync(request, ct);
        }
        catch (StorageUnavailableException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new StorageUnavailableException("Не вдалося завантажити файл у сховище.", ex);
        }
    }

    public async Task<PresignedUrlResult> GetPresignedUrlAsync(string key, CancellationToken ct = default)
    {
        EnsureConfigured();
        try
        {
            var minutes = _options.PresignedUrlExpiryMinutes > 0 ? _options.PresignedUrlExpiryMinutes : 15;
            var expiresAt = _timeProvider.GetUtcNow().UtcDateTime.AddMinutes(minutes);

            var request = new GetPreSignedUrlRequest
            {
                BucketName = _options.BucketName,
                Key = key,
                Verb = HttpVerb.GET,
                Expires = expiresAt
            };

            var url = await _clientLazy.Value.GetPreSignedURLAsync(request);
            return new PresignedUrlResult(url, expiresAt);
        }
        catch (StorageUnavailableException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new StorageUnavailableException("Не вдалося згенерувати посилання на файл.", ex);
        }
    }

    public async Task DeleteAsync(string key, CancellationToken ct = default)
    {
        EnsureConfigured();
        try
        {
            var request = new DeleteObjectRequest
            {
                BucketName = _options.BucketName,
                Key = key
            };

            await _clientLazy.Value.DeleteObjectAsync(request, ct);
        }
        catch (StorageUnavailableException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new StorageUnavailableException("Не вдалося видалити файл зі сховища.", ex);
        }
    }

    private void EnsureConfigured()
    {
        if (string.IsNullOrWhiteSpace(_options.BucketName) ||
            (_ownsClient && (string.IsNullOrWhiteSpace(_options.ServiceUrl) ||
                             string.IsNullOrWhiteSpace(_options.Region) ||
                             string.IsNullOrWhiteSpace(_options.AccessKeyId) ||
                             string.IsNullOrWhiteSpace(_options.SecretAccessKey))))
        {
            throw new StorageUnavailableException("Об'єктне сховище не налаштовано.");
        }
    }

    private IAmazonS3 CreateS3Client()
    {
        EnsureConfigured();

        var credentials = new BasicAWSCredentials(_options.AccessKeyId, _options.SecretAccessKey);
        var config = new AmazonS3Config
        {
            ServiceURL = _options.ServiceUrl,
            ForcePathStyle = true,
            AuthenticationRegion = _options.Region,
            RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
            ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED
        };

        return new AmazonS3Client(credentials, config);
    }

    public void Dispose()
    {
        if (_ownsClient && _clientLazy.IsValueCreated)
            _clientLazy.Value.Dispose();
    }
}