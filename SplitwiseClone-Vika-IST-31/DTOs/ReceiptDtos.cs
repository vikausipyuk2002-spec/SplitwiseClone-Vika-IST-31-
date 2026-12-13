namespace SplitwiseClone.DTOs;

public record ReceiptResponseDto(
    string Url,
    DateTime ExpiresAt,
    string ContentType,
    string FileName);