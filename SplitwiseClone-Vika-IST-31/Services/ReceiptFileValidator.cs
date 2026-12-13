using Microsoft.Extensions.Options;
using SplitwiseClone.Exceptions;

namespace SplitwiseClone.Services;

public record ValidatedReceiptFile(string ContentType, string Extension, string SafeFileName);

public interface IReceiptFileValidator
{
    ValidatedReceiptFile Validate(Stream stream, long length, string? originalFileName);
}

public class ReceiptFileValidator(IOptions<StorageOptions> options) : IReceiptFileValidator
{
    private const int MaxFileNameLength = 100;

    public ValidatedReceiptFile Validate(Stream stream, long length, string? originalFileName)
    {
        if (stream is null || length <= 0)
            throw new CustomValidationException(["Файл порожній або відсутній."]);

        var maxBytes = options.Value.MaxFileSizeBytes > 0
            ? options.Value.MaxFileSizeBytes
            : 5 * 1024 * 1024;

        if (length > maxBytes)
            throw new CustomValidationException([$"Розмір файлу перевищує ліміт {maxBytes / (1024 * 1024)} МБ."]);

        if (!stream.CanSeek)
            throw new CustomValidationException(["Потік файлу не підтримує перемотування."]);

        stream.Position = 0;
        Span<byte> header = stackalloc byte[12];
        var bytesRead = stream.Read(header);
        stream.Position = 0;

        if (bytesRead < 3)
            throw new CustomValidationException(["Некоректний або пошкоджений файл."]);

        var (contentType, extension) = DetectFileType(header[..bytesRead]);
        if (contentType is null || extension is null)
            throw new CustomValidationException(["Дозволені лише зображення JPEG, PNG або WebP."]);

        var safeFileName = SanitizeFileName(originalFileName, extension);
        return new ValidatedReceiptFile(contentType, extension, safeFileName);
    }

    private static (string? ContentType, string? Extension) DetectFileType(ReadOnlySpan<byte> header)
    {
        // JPEG: FF D8 FF
        if (header.Length >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF)
            return ("image/jpeg", ".jpg");

        // PNG: 89 50 4E 47 0D 0A 1A 0A
        if (header.Length >= 8 &&
            header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47 &&
            header[4] == 0x0D && header[5] == 0x0A && header[6] == 0x1A && header[7] == 0x0A)
            return ("image/png", ".png");

        // WebP: RIFF....WEBP
        if (header.Length >= 12 &&
            header[0] == 0x52 && header[1] == 0x49 && header[2] == 0x46 && header[3] == 0x46 &&
            header[8] == 0x57 && header[9] == 0x45 && header[10] == 0x42 && header[11] == 0x50)
            return ("image/webp", ".webp");

        return (null, null);
    }

    private static string SanitizeFileName(string? fileName, string extension)
    {
        var nameOnly = string.IsNullOrWhiteSpace(fileName)
            ? $"receipt{extension}"
            : Path.GetFileName(fileName.Replace('\\', '/'));

        var invalidChars = Path.GetInvalidFileNameChars();
        var cleaned = new string(nameOnly.Where(c => !invalidChars.Contains(c)).ToArray()).Trim();

        if (string.IsNullOrWhiteSpace(cleaned))
            cleaned = $"receipt{extension}";

        if (cleaned.Length > MaxFileNameLength)
        {
            var ext = Path.GetExtension(cleaned);
            var baseName = Path.GetFileNameWithoutExtension(cleaned);
            var allowedBase = Math.Max(1, MaxFileNameLength - ext.Length);
            cleaned = baseName[..Math.Min(baseName.Length, allowedBase)] + ext;
        }

        return cleaned;
    }
}