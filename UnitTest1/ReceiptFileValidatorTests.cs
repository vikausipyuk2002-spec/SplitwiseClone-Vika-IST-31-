using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using SplitwiseClone.Exceptions;
using SplitwiseClone.Services;
using Xunit;

namespace UnitTest1;

public class ReceiptFileValidatorTests
{
    private readonly ReceiptFileValidator _validator = new(
        Options.Create(new StorageOptions { MaxFileSizeBytes = 5 * 1024 * 1024 }));

    [Fact]
    public void Validate_ValidJpeg_ReturnsMetadataAndRewindsStream()
    {
        byte[] bytes = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10];
        using var ms = new MemoryStream(bytes);

        var result = _validator.Validate(ms, bytes.Length, "receipt.jpg");

        Assert.Equal("image/jpeg", result.ContentType);
        Assert.Equal(".jpg", result.Extension);
        Assert.Equal("receipt.jpg", result.SafeFileName);
        Assert.Equal(0, ms.Position);
    }

    [Fact]
    public void Validate_ValidPng_ReturnsMetadataAndRewindsStream()
    {
        byte[] bytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00];
        using var ms = new MemoryStream(bytes);

        var result = _validator.Validate(ms, bytes.Length, "photo.png");

        Assert.Equal("image/png", result.ContentType);
        Assert.Equal(".png", result.Extension);
        Assert.Equal(0, ms.Position);
    }

    [Fact]
    public void Validate_ValidWebP_ReturnsMetadataAndRewindsStream()
    {
        byte[] bytes = [0x52, 0x49, 0x46, 0x46, 0x24, 0x00, 0x00, 0x00, 0x57, 0x45, 0x42, 0x50, 0x56];
        using var ms = new MemoryStream(bytes);

        var result = _validator.Validate(ms, bytes.Length, "scan.webp");

        Assert.Equal("image/webp", result.ContentType);
        Assert.Equal(".webp", result.Extension);
        Assert.Equal(0, ms.Position);
    }

    [Fact]
    public void Validate_EmptyFile_ThrowsValidationException()
    {
        using var ms = new MemoryStream();

        Assert.Throws<CustomValidationException>(() =>
            _validator.Validate(ms, 0, "empty.jpg"));
    }

    [Fact]
    public void Validate_TooLargeFile_ThrowsValidationException()
    {
        byte[] bytes = [0xFF, 0xD8, 0xFF, 0xE0];
        using var ms = new MemoryStream(bytes);
        long overLimit = 5 * 1024 * 1024 + 1;

        Assert.Throws<CustomValidationException>(() =>
            _validator.Validate(ms, overLimit, "huge.jpg"));
    }

    [Theory]
    [InlineData("Hello, this is plain text", "fake.jpg")]
    [InlineData("MZ\x90\x00\x03\x00\x00\x00", "virus.exe.jpg")]
    public void Validate_SpoofedExtension_ThrowsValidationException(string content, string fileName)
    {
        var bytes = System.Text.Encoding.ASCII.GetBytes(content);
        using var ms = new MemoryStream(bytes);

        Assert.Throws<CustomValidationException>(() =>
            _validator.Validate(ms, bytes.Length, fileName));
    }

    [Fact]
    public void Validate_TooShortFile_ThrowsValidationException()
    {
        byte[] bytes = [0xFF, 0xD8];
        using var ms = new MemoryStream(bytes);

        Assert.Throws<CustomValidationException>(() =>
            _validator.Validate(ms, bytes.Length, "short.jpg"));
    }

    [Fact]
    public void Validate_FileNameWithPath_SanitizesPath()
    {
        byte[] bytes = [0xFF, 0xD8, 0xFF, 0xE0];
        using var ms = new MemoryStream(bytes);

        var result = _validator.Validate(ms, bytes.Length, @"..\..\secret\folder\my_receipt.jpg");

        Assert.Equal("my_receipt.jpg", result.SafeFileName);
    }
}