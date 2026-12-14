using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using task2.Configuration;
using task2.Data;
using task2.Domain.Entities;
using task2.Domain.Storage;
using task2.Dtos;
using task2.Exceptions;
using task2.Services.Interfaces;
using task2.Validators;

namespace task2.Services.Implemetations;

public class ReceiptService : IReceiptService
{
    private readonly SplitwiseDbContext _context;
    private readonly IFileStorageService _storage;
    private readonly StorageOptions _options;
    private readonly ILogger<ReceiptService> _logger;

    public ReceiptService(
        SplitwiseDbContext context,
        IFileStorageService storage,
        IOptions<StorageOptions> options,
        ILogger<ReceiptService> logger)
    {
        _context = context;
        _storage = storage;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<ReceiptResponse> UploadAsync(
        Guid expenseId, Guid currentUserId, Stream content, long length, string? fileName,
        CancellationToken ct = default)
    {
        var expense = await GetAccessibleExpenseAsync(expenseId, currentUserId, ct);

        var file = ReceiptFileValidator.Validate(content, length, fileName, _options.MaxFileSizeBytes);

        var oldKey = expense.ReceiptKey;
        var newKey = $"receipts/{expense.Id}/{Guid.NewGuid()}.{file.Extension}";

        await _storage.UploadAsync(newKey, content, file.ContentType, ct);

        expense.ReceiptKey = newKey;
        expense.ReceiptContentType = file.ContentType;
        expense.ReceiptFileName = file.SafeFileName;
        expense.UpdatedAt = DateTime.UtcNow;

        try
        {
            await _context.SaveChangesAsync(ct);
        }
        catch
        {
            await TryDeleteAsync(newKey);
            throw;
        }

        if (oldKey is not null)
            await TryDeleteAsync(oldKey);

        return ToResponse(expense);
    }

    public async Task<ReceiptResponse> GetAsync(Guid expenseId, Guid currentUserId, CancellationToken ct = default)
    {
        var expense = await GetAccessibleExpenseAsync(expenseId, currentUserId, ct);

        if (expense.ReceiptKey is null)
            throw new NotFoundException("Receipt not found");

        return ToResponse(expense);
    }

    public async Task DeleteAsync(Guid expenseId, Guid currentUserId, CancellationToken ct = default)
    {
        var expense = await GetAccessibleExpenseAsync(expenseId, currentUserId, ct);

        if (expense.ReceiptKey is null)
            throw new NotFoundException("Receipt not found");

        await _storage.DeleteAsync(expense.ReceiptKey, ct);

        expense.ReceiptKey = null;
        expense.ReceiptContentType = null;
        expense.ReceiptFileName = null;
        expense.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync(ct);
    }

    private async Task<Expense> GetAccessibleExpenseAsync(Guid expenseId, Guid userId, CancellationToken ct)
    {
        var expense = await _context.Expenses
            .Include(e => e.Splits)
            .FirstOrDefaultAsync(e => e.Id == expenseId, ct);

        if (expense is null)
            throw new NotFoundException("Expense not found");

        if (expense.CreatedById == userId || expense.Splits.Any(s => s.UserId == userId))
            return expense;

        if (expense.GroupId is { } groupId
            && await _context.GroupMembers.AnyAsync(m => m.GroupId == groupId && m.UserId == userId, ct))
            return expense;

        throw new ForbiddenException("Ви не маєте доступу до цієї витрати.");
    }

    private ReceiptResponse ToResponse(Expense expense)
    {
        var url = _storage.GetDownloadUrl(expense.ReceiptKey!);
        return new ReceiptResponse(url.Url, url.ExpiresAt, expense.ReceiptContentType!, expense.ReceiptFileName!);
    }

    private async Task TryDeleteAsync(string key)
    {
        try
        {
            await _storage.DeleteAsync(key, CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not delete receipt object {Key} from storage", key);
        }
    }
}