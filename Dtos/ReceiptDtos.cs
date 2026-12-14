namespace task2.Dtos;

public record ReceiptResponse(
    string Url,
    DateTimeOffset ExpiresAt,
    string ContentType,
    string FileName
);