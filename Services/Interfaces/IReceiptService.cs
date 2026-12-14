using task2.Dtos;

namespace task2.Services.Interfaces;

public interface IReceiptService
{
    Task<ReceiptResponse> UploadAsync(
        Guid expenseId, Guid currentUserId, Stream content, long length, string? fileName,
        CancellationToken ct = default);

    Task<ReceiptResponse> GetAsync(Guid expenseId, Guid currentUserId, CancellationToken ct = default);

    Task DeleteAsync(Guid expenseId, Guid currentUserId, CancellationToken ct = default);
}